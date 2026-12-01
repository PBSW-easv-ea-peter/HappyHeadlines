using ArticleService.Cache;
using ArticleService.Repositories;
using ArticleService.Setup;
using Messaging.Events;
using Microsoft.Extensions.Options;
using Polly.Registry;

namespace ArticleService.Publishing;

// The one place a published article is written (D9). Used by both publish variants:
//   async - ArticleQueueConsumer, for each PublishedArticleEvent on the queue
//   sync  - PublishedArticlesController, called directly by PublishService
// so a sync/async measurement only differs in transport, not in the work done.
public sealed class PublishedArticleWriter(
    IArticleWriteRepository repository,
    IArticleCache cache,
    ResiliencePipelineProvider<string> pipelines,
    IOptionsMonitor<ArticleWriteOptions> options,
    ILogger<PublishedArticleWriter> logger)
{
    // Returns the new article id, or null if an article for this DraftId was already stored.
    // Throws ArgumentException for an unknown location or section (retrying will never help),
    // and lets shard failures (e.g. BrokenCircuitException) through to the caller.
    public async Task<Guid?> StoreAsync(PublishedArticleEvent published, CancellationToken cancellationToken = default)
    {
        // An unknown location has no pipeline - that is a bad request, not a transient failure.
        if (!pipelines.TryGetPipeline(ShardResilience.PipelineKey(published.Location), out var pipeline))
        {
            throw new ArgumentException($"Unknown location '{published.Location}'.");
        }

        // R-08: artificial write latency for the load test. 0 unless configured; when used, say so.
        // Before the pipeline, so a retry doesn't wait twice.
        int delayMs = options.CurrentValue.DelayMs;
        if (delayMs > 0)
        {
            await Task.Delay(delayMs, cancellationToken);
        }

        Guid? articleId = await pipeline.ExecuteAsync(
            async _ => await repository.CreatePublishedAsync(published), cancellationToken);

        if (articleId is Guid id)
        {
            logger.LogInformation("Stored article for draft {DraftId} in {Location}",
                published.DraftId, published.Location);

            // Put it on the cached front page now instead of at the next hourly refresh.
            // Never throws - a cache failure must not fail a write that already happened.
            await cache.RefreshArticleAsync(published.Location.ToUpperInvariant(), id);
        }
        else
        {
            logger.LogInformation("Article for draft {DraftId} already stored - ignoring repeat",
                published.DraftId);
        }

        return articleId;
    }
}

public sealed class ArticleWriteOptions
{
    public const string Section = "ArticleWrite";

    public int DelayMs { get; set; }
}
