using Messaging.Events;
using Messaging.Exchanges;
using Messaging.RoutingKeys;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;
using Moq;
using Polly.CircuitBreaker;
using Polly.Timeout;
using PublishService.Features.Publish;
using PublishService.Shared;
using PublishService.Shared.Exceptions;
using PublishService.Shared.External;
using PublishService.Shared.Models;
using RabbitMQ.Client.Exceptions;
using Xunit;

namespace PublishService.Tests.Features;

public class PublishDraftHandlerTests
{
    private static readonly Guid DraftId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly Mock<IHttpDraftClient> _draftClient = new();
    private readonly Mock<IRabbitMqService> _rabbitMq = new();
    private readonly Mock<IProfanityClient> _profanityClient = new();
    private readonly Mock<IArticleClient> _articleClient = new();
    private readonly PublishModeState _publishMode = new(); // Async unless a test switches it
    private readonly PublishDraftHandler _handler;

    public PublishDraftHandlerTests()
    {
        _handler = new PublishDraftHandler(
            _draftClient.Object, Mock.Of<ILogger<PublishDraftHandler>>(), _rabbitMq.Object, _profanityClient.Object,
            _articleClient.Object, _publishMode);
        _draftClient.Setup(c => c.MarkPublishedAsync(DraftId)).ReturnsAsync(true);

        // Default: the text is clean. Profanity tests override this.
        _profanityClient
            .Setup(p => p.CheckAsync(It.IsAny<string>()))
            .ReturnsAsync(new ProfanityCheckResult([], Unavailable: false));
    }

    private static DraftDTO MakeDraft(DraftStatus status) => new()
    {
        Id = DraftId,
        JournalistName = "Ava Martinez",
        SectionName = "Technology",
        Title = "Title",
        Location = "EU",
        CreatedDate = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc),
        BreadText = "Body",
        Status = status
    };

    private void VerifyNothingPublished()
    {
        _rabbitMq.Verify(r => r.PublishAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _draftClient.Verify(c => c.MarkPublishedAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_ApprovedDraft_QueuesEventAndMarksDraftPublished()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        PublishedArticleEvent? published = null;
        _rabbitMq
            .Setup(r => r.PublishAsync(It.IsAny<object>(), PublishedArticlesExchange.Name, PublishedArticleRKeys.ArticlePublished))
            .Callback((object message, string _, string _) => published = (PublishedArticleEvent)message)
            .Returns(Task.CompletedTask);

        var result = await _handler.PublishAsync(DraftId);

        var accepted = Assert.IsType<Accepted<PublishDraftResponse>>(result);
        Assert.NotNull(published);
        Assert.Equal(DraftId, published.DraftId);
        Assert.Equal("Ava Martinez", published.JournalistName);
        Assert.Equal("Technology", published.SectionName);
        Assert.Equal("EU", published.Location);
        Assert.Equal(published.Id, accepted.Value!.EventId);
        _draftClient.Verify(c => c.MarkPublishedAsync(DraftId), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_QueuesEventBeforeMarkingDraft()
    {
        // Marking first could leave a Published draft without an article if queueing failed.
        var calls = new List<string>();
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _rabbitMq
            .Setup(r => r.PublishAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<string>()))
            .Callback(() => calls.Add("queue"))
            .Returns(Task.CompletedTask);
        _draftClient.Setup(c => c.MarkPublishedAsync(DraftId)).Callback(() => calls.Add("mark")).ReturnsAsync(true);

        await _handler.PublishAsync(DraftId);

        Assert.Equal(["queue", "mark"], calls);
    }

    // ── Sync variant (R-04) ─────────────────────────────────────────────────────

    [Fact]
    public async Task PublishAsync_Sync_StoresInArticleServiceInsteadOfQueueing()
    {
        _publishMode.Set(PublishMode.Sync);
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        PublishedArticleEvent? stored = null;
        _articleClient
            .Setup(a => a.StoreAsync(It.IsAny<PublishedArticleEvent>()))
            .Callback((PublishedArticleEvent e) => stored = e)
            .ReturnsAsync(ArticleStoreResult.Created);

        var result = await _handler.PublishAsync(DraftId);

        var created = Assert.IsType<Created<PublishDraftResponse>>(result);
        Assert.Equal("Sync", created.Value!.Variant);
        Assert.Equal(DraftId, stored!.DraftId);
        _rabbitMq.Verify(r => r.PublishAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _draftClient.Verify(c => c.MarkPublishedAsync(DraftId), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_Async_ReturnsAcceptedWithVariant()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));

        var result = await _handler.PublishAsync(DraftId);

        var accepted = Assert.IsType<Accepted<PublishDraftResponse>>(result);
        Assert.Equal("Async", accepted.Value!.Variant);
        _articleClient.Verify(a => a.StoreAsync(It.IsAny<PublishedArticleEvent>()), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_Sync_AlreadyStored_StillCreated()
    {
        // A repeated publish of the same draft: ArticleService already has it, nothing is lost.
        _publishMode.Set(PublishMode.Sync);
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _articleClient.Setup(a => a.StoreAsync(It.IsAny<PublishedArticleEvent>()))
            .ReturnsAsync(ArticleStoreResult.AlreadyStored);

        var result = await _handler.PublishAsync(DraftId);

        Assert.IsType<Created<PublishDraftResponse>>(result);
    }

    [Theory]
    [MemberData(nameof(ResilienceFailures))]
    public async Task PublishAsync_Sync_ArticleServiceDown_ThrowsAndLeavesDraftApproved(Exception failure)
    {
        _publishMode.Set(PublishMode.Sync);
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _articleClient.Setup(a => a.StoreAsync(It.IsAny<PublishedArticleEvent>())).ThrowsAsync(failure);

        await Assert.ThrowsAsync<InfrastructureException>(() => _handler.PublishAsync(DraftId));
        _draftClient.Verify(c => c.MarkPublishedAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_Sync_Rejected_Returns422AndLeavesDraftApproved()
    {
        _publishMode.Set(PublishMode.Sync);
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _articleClient.Setup(a => a.StoreAsync(It.IsAny<PublishedArticleEvent>()))
            .ReturnsAsync(ArticleStoreResult.Rejected);

        var result = await _handler.PublishAsync(DraftId);

        var problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, problem.StatusCode);
        _draftClient.Verify(c => c.MarkPublishedAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public void PublishModeState_DefaultsToAsync_AndReturnsPreviousOnSet()
    {
        var state = new PublishModeState();

        Assert.Equal(PublishMode.Async, state.Current);
        Assert.Equal(PublishMode.Async, state.Set(PublishMode.Sync));
        Assert.Equal(PublishMode.Sync, state.Current);
    }

    // ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task PublishAsync_UnknownDraft_ReturnsNotFound()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync((DraftDTO?)null);

        var result = await _handler.PublishAsync(DraftId);

        Assert.IsType<NotFound>(result);
        VerifyNothingPublished();
    }

    [Theory]
    [InlineData(DraftStatus.WorkInProgress)]
    [InlineData(DraftStatus.PendingApproval)]
    [InlineData(DraftStatus.Published)]
    [InlineData(DraftStatus.Archived)]
    public async Task PublishAsync_DraftNotApproved_ReturnsConflict(DraftStatus status)
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(status));

        var result = await _handler.PublishAsync(DraftId);

        Assert.IsType<Conflict<string>>(result);
        VerifyNothingPublished();
    }

    [Fact]
    public async Task PublishAsync_DraftServiceDown_ThrowsInfrastructureException()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ThrowsAsync(new HttpRequestException("refused"));

        await Assert.ThrowsAsync<InfrastructureException>(() => _handler.PublishAsync(DraftId));
        VerifyNothingPublished();
    }

    public static TheoryData<Exception> ResilienceFailures => new()
    {
        new BrokenCircuitException(),
        new TimeoutRejectedException()
    };

    [Theory]
    [MemberData(nameof(ResilienceFailures))]
    public async Task PublishAsync_DraftServicePipelineGivesUp_ThrowsInfrastructureException(Exception failure)
    {
        // Without these in the catch, an open circuit would surface as a 500 instead of a 503.
        _draftClient.Setup(c => c.GetAsync(DraftId)).ThrowsAsync(failure);

        await Assert.ThrowsAsync<InfrastructureException>(() => _handler.PublishAsync(DraftId));
        VerifyNothingPublished();
    }

    [Fact]
    public async Task PublishAsync_BrokerDown_ThrowsAndLeavesDraftApproved()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _rabbitMq
            .Setup(r => r.PublishAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<string>()))
            .ThrowsAsync(new BrokerUnreachableException(new Exception("refused")));

        await Assert.ThrowsAsync<InfrastructureException>(() => _handler.PublishAsync(DraftId));
        _draftClient.Verify(c => c.MarkPublishedAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_MarkingFails_ThrowsSoTheClientCanRetry()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _draftClient.Setup(c => c.MarkPublishedAsync(DraftId)).ThrowsAsync(new HttpRequestException("refused"));

        var ex = await Assert.ThrowsAsync<InfrastructureException>(() => _handler.PublishAsync(DraftId));
        Assert.Contains("again", ex.Message);
    }

    [Fact]
    public async Task PublishAsync_DraftServiceRefusesTransition_StillAccepted()
    {
        // The event is already queued, so the article will appear either way.
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _draftClient.Setup(c => c.MarkPublishedAsync(DraftId)).ReturnsAsync(false);

        var result = await _handler.PublishAsync(DraftId);

        Assert.IsType<Accepted<PublishDraftResponse>>(result);
    }

    [Fact]
    public async Task PublishAsync_ChecksTitleAndBodyBeforeQueueing()
    {
        var calls = new List<string>();
        string? checkedText = null;
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _profanityClient
            .Setup(p => p.CheckAsync(It.IsAny<string>()))
            .Callback((string text) => { checkedText = text; calls.Add("check"); })
            .ReturnsAsync(new ProfanityCheckResult([], Unavailable: false));
        _rabbitMq
            .Setup(r => r.PublishAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<string>()))
            .Callback(() => calls.Add("queue"))
            .Returns(Task.CompletedTask);

        await _handler.PublishAsync(DraftId);

        Assert.Equal(["check", "queue"], calls);
        Assert.Contains("Title", checkedText);
        Assert.Contains("Body", checkedText);
    }

    [Fact]
    public async Task PublishAsync_ProfanityFound_RefusesAndFlagsDraft()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _profanityClient
            .Setup(p => p.CheckAsync(It.IsAny<string>()))
            .ReturnsAsync(new ProfanityCheckResult(["stupid"], Unavailable: false));
        _draftClient.Setup(c => c.FlagProfanityAsync(DraftId, It.IsAny<IReadOnlyList<string>>())).ReturnsAsync(true);

        var result = await _handler.PublishAsync(DraftId);

        var problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, problem.StatusCode);
        Assert.Contains("stupid", problem.ProblemDetails.Detail);
        _draftClient.Verify(c => c.FlagProfanityAsync(DraftId,
            It.Is<IReadOnlyList<string>>(w => w.SequenceEqual(new[] { "stupid" }))), Times.Once);
        VerifyNothingPublished();
    }

    [Fact]
    public async Task PublishAsync_ProfanityFoundAndFlaggingFails_StillRefuses()
    {
        // Storing the words is best effort - the article must not be published either way.
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _profanityClient
            .Setup(p => p.CheckAsync(It.IsAny<string>()))
            .ReturnsAsync(new ProfanityCheckResult(["stupid"], Unavailable: false));
        _draftClient
            .Setup(c => c.FlagProfanityAsync(DraftId, It.IsAny<IReadOnlyList<string>>()))
            .ThrowsAsync(new HttpRequestException("refused"));

        var result = await _handler.PublishAsync(DraftId);

        var problem = Assert.IsType<ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, problem.StatusCode);
        VerifyNothingPublished();
    }

    [Fact]
    public async Task PublishAsync_ProfanityServiceDown_FailsClosed()
    {
        _draftClient.Setup(c => c.GetAsync(DraftId)).ReturnsAsync(MakeDraft(DraftStatus.Approved));
        _profanityClient
            .Setup(p => p.CheckAsync(It.IsAny<string>()))
            .ReturnsAsync(ProfanityCheckResult.NotChecked);

        await Assert.ThrowsAsync<InfrastructureException>(() => _handler.PublishAsync(DraftId));
        VerifyNothingPublished();
        _draftClient.Verify(c => c.FlagProfanityAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<string>>()), Times.Never);
    }
}
