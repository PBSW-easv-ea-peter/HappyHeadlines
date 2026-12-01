using System.Diagnostics;
using Messaging.Events;
using Messaging.Exchanges;
using Messaging.RoutingKeys;
using Polly.CircuitBreaker;
using Polly.Timeout;
using PublishService.Shared;
using PublishService.Shared.Exceptions;
using PublishService.Shared.External;
using PublishService.Shared.Models;

namespace PublishService.Features.Publish;

public interface IPublishDraftHandler
{
    Task<IResult> PublishAsync(Guid id);
}

// Checks an approved draft for profanity, turns it into a PublishedArticleEvent on the queue,
// which ArticleService stores as an article, and then marks the draft as published in DraftService.
//
// The event is queued before the draft is marked, so a failure in between leaves the draft
// Approved and publishing it again is safe: ArticleService ignores a second event for the
// same DraftId. Marking first would risk a Published draft without an article.
//
// Two variants (spm 1, R-04), chosen per request from PublishModeState:
//   Async - the event goes on the queue and ArticleService stores it later (202 Accepted)
//   Sync  - the event is posted to ArticleService, which stores it before answering (201 Created)
// Both make ArticleService do exactly the same write (D9), so a measurement only shows transport.
public class PublishDraftHandler(
    IHttpDraftClient draftClient,
    ILogger<PublishDraftHandler> logger,
    IRabbitMqService rabbitMqService,
    IProfanityClient profanityClient,
    IArticleClient articleClient,
    PublishModeState publishMode)
    : IPublishDraftHandler
{
    public async Task<IResult> PublishAsync(Guid id)
    {
        DraftDTO? draft;
        try
        {
            draft = await draftClient.GetAsync(id);
        }
        catch (Exception ex) when (IsDependencyFailure(ex))
        {
            logger.LogError(ex, "Could not get draft {DraftId} from DraftService", id);
            throw new InfrastructureException("DraftService is unavailable. Please try again.", ex);
        }

        if (draft == null)
        {
            return Results.NotFound();
        }

        if (draft.Status != DraftStatus.Approved)
        {
            return Results.Conflict(draft.Status == DraftStatus.Published
                ? "The draft is already published."
                : $"Only approved drafts can be published. This draft is {draft.Status}.");
        }

        // The gate before publishing (architecture handout). DraftService also checks on submit,
        // but only as early feedback for the editor (and that check fails open), while the banned-word
        // list can change after submit. Fails closed: if ProfanityService can't answer, nothing is
        // published, because an unchecked article on the site can't be taken back.
        var profanity = await profanityClient.CheckAsync($"{draft.Title}\n{draft.BreadText}");
        if (profanity.Unavailable)
        {
            throw new InfrastructureException("The article could not be checked for profanity. Please try again.");
        }

        if (profanity.IsProfane)
        {
            return await RefuseProfaneAsync(draft.Id, profanity.BannedWords);
        }

        PublishedArticleEvent publishedArticleEvent = new()
        {
            Id = Guid.NewGuid(),
            DraftId = draft.Id,
            JournalistName = draft.JournalistName,
            SectionName = draft.SectionName,
            Title = draft.Title,
            Location = draft.Location,
            CreatedDate = draft.CreatedDate,
            PublishDate = DateTime.UtcNow,
            BreadText = draft.BreadText
        };

        // R-04: the only difference between the variants is how the event reaches ArticleService.
        // Read once, so a switch during this request can't mix the two.
        PublishMode variant = publishMode.Current;
        Activity.Current?.SetTag("publish.variant", variant.ToString());

        if (variant == PublishMode.Sync)
        {
            ArticleStoreResult stored = await StoreSyncAsync(publishedArticleEvent);
            if (stored == ArticleStoreResult.Rejected)
            {
                // The async variant can't tell the caller this: the consumer discards the event
                // as a poison message after the 202 has already been sent.
                return Results.Problem(
                    detail: "ArticleService rejected the article (unknown location or section).",
                    statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        }
        else
        {
            await QueueAsync(publishedArticleEvent, id);
        }

        logger.LogInformation("Draft {DraftId} published via {PublishVariant} as event {EventId}",
            draft.Id, variant, publishedArticleEvent.Id);

        try
        {
            await draftClient.MarkPublishedAsync(id);
        }
        catch (Exception ex) when (IsDependencyFailure(ex))
        {
            logger.LogError(ex, "Draft {DraftId} was queued but could not be marked as published", id);
            throw new InfrastructureException(
                "The article was queued, but the draft could not be marked as published. Publish it again to retry.", ex);
        }

        var response = new PublishDraftResponse(
            draft.Id, publishedArticleEvent.Id, publishedArticleEvent.PublishDate, variant.ToString());

        // The status code states the guarantee: 201 = the article is stored now,
        // 202 = it is on the queue and will be stored later.
        return variant == PublishMode.Sync
            ? Results.Created($"/api/articles/{draft.Location.ToUpperInvariant()}", response)
            : Results.Accepted(value: response);
    }

    private async Task QueueAsync(PublishedArticleEvent publishedArticleEvent, Guid id)
    {
        try
        {
            await rabbitMqService.PublishAsync(
                message: publishedArticleEvent,
                exchange: PublishedArticlesExchange.Name,
                routingKey: PublishedArticleRKeys.ArticlePublished);
        }
        catch (Exception ex)
        {
            // Broker down, message not confirmed, or no queue bound to receive it.
            logger.LogError(ex, "Could not queue draft {DraftId} for publishing", id);
            throw new InfrastructureException("The article could not be queued for publishing. Please try again.", ex);
        }
    }

    private async Task<ArticleStoreResult> StoreSyncAsync(PublishedArticleEvent publishedArticleEvent)
    {
        try
        {
            return await articleClient.StoreAsync(publishedArticleEvent);
        }
        catch (Exception ex) when (IsDependencyFailure(ex))
        {
            // ArticleService or its shard is down. Nothing is stored and the draft stays Approved,
            // so publishing again is safe - unlike async, the caller learns this right away.
            logger.LogError(ex, "Could not store draft {DraftId} in ArticleService", publishedArticleEvent.DraftId);
            throw new InfrastructureException("ArticleService is unavailable. Please try again.", ex);
        }
    }

    // The draft is kept (still Approved) and the words are stored on it, so the editor can see
    // why it wasn't published. Storing them is best effort: the publish is refused either way.
    private async Task<IResult> RefuseProfaneAsync(Guid draftId, IReadOnlyList<string> bannedWords)
    {
        logger.LogInformation("Draft {DraftId} not published. {BannedWordCount} banned words found",
            draftId, bannedWords.Count);

        try
        {
            await draftClient.FlagProfanityAsync(draftId, bannedWords);
        }
        catch (Exception ex) when (IsDependencyFailure(ex))
        {
            logger.LogWarning("Could not store flagged words on draft {DraftId}. Reason: {Reason}",
                draftId, ex.GetType().Name);
        }

        return Results.Problem(
            detail: $"Not published: the article contains {bannedWords.Count} banned word(s): {string.Join(", ", bannedWords)}. The draft is kept with the words flagged.",
            statusCode: StatusCodes.Status422UnprocessableEntity);
    }

    // DraftService or ArticleService unreachable, error status after retries, circuit open,
    // or an attempt timed out.
    private static bool IsDependencyFailure(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or BrokenCircuitException or TimeoutRejectedException;
}
