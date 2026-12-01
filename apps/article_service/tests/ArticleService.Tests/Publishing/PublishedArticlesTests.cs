using System.Diagnostics;
using ArticleService.Cache;
using ArticleService.Controllers;
using ArticleService.Publishing;
using ArticleService.Repositories;
using ArticleService.Setup;
using Messaging.Events;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Polly;
using Polly.CircuitBreaker;
using Polly.Registry;
using Xunit;

namespace ArticleService.Tests.Publishing;

// The sync publish endpoint (R-04) and the shared write path incl. the artificial delay (R-08).
public class PublishedArticlesTests
{
    private static readonly Guid ArticleId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly Mock<IArticleWriteRepository> _repository = new();
    private readonly Mock<IArticleCache> _cache = new();
    private readonly ArticleWriteOptions _options = new();

    private PublishedArticleWriter Writer()
    {
        var pipelines = new ResiliencePipelineRegistry<string>();
        pipelines.TryAddBuilder(ShardResilience.PipelineKey("EU"), (_, _) => { });

        var options = Mock.Of<IOptionsMonitor<ArticleWriteOptions>>(o => o.CurrentValue == _options);

        return new PublishedArticleWriter(_repository.Object, _cache.Object, pipelines, options,
            NullLogger<PublishedArticleWriter>.Instance);
    }

    private PublishedArticlesController Controller()
        => new(Writer(), NullLogger<PublishedArticlesController>.Instance);

    [Fact]
    public async Task Store_NewArticle_Returns201WithLocation()
    {
        _repository.Setup(r => r.CreatePublishedAsync(It.IsAny<PublishedArticleEvent>())).ReturnsAsync(ArticleId);

        var result = await Controller().Store(Event(), CancellationToken.None);

        var created = Assert.IsType<CreatedResult>(result);
        Assert.Equal($"/api/articles/EU/{ArticleId}", created.Location);
    }

    [Fact]
    public async Task Store_SameDraftAgain_Returns200AndDoesNotRefreshCache()
    {
        // A repeated sync call (e.g. a retry) hits the unique DraftId and stores nothing new.
        _repository.Setup(r => r.CreatePublishedAsync(It.IsAny<PublishedArticleEvent>())).ReturnsAsync((Guid?)null);

        var result = await Controller().Store(Event(), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        _cache.Verify(c => c.RefreshArticleAsync(It.IsAny<string>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task Store_UnknownLocation_Returns400WithoutWriting()
    {
        var result = await Controller().Store(Event(location: "XX"), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        _repository.Verify(r => r.CreatePublishedAsync(It.IsAny<PublishedArticleEvent>()), Times.Never);
    }

    [Fact]
    public async Task Store_ShardCircuitOpen_Returns503()
    {
        _repository.Setup(r => r.CreatePublishedAsync(It.IsAny<PublishedArticleEvent>()))
            .ThrowsAsync(new BrokenCircuitException());

        var result = await Controller().Store(Event(), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.StatusCode);
    }

    [Fact]
    public async Task StoreAsync_WithDelay_WaitsBeforeWriting()
    {
        _options.DelayMs = 200;
        _repository.Setup(r => r.CreatePublishedAsync(It.IsAny<PublishedArticleEvent>())).ReturnsAsync(ArticleId);

        var stopwatch = Stopwatch.StartNew();
        await Writer().StoreAsync(Event());

        Assert.True(stopwatch.ElapsedMilliseconds >= 190, $"Took {stopwatch.ElapsedMilliseconds} ms");
    }

    private static PublishedArticleEvent Event(string location = "EU") => new()
    {
        Id = Guid.NewGuid(),
        DraftId = Guid.NewGuid(),
        JournalistName = "Test Journalist",
        SectionName = "Politics",
        Title = "Test title",
        Location = location,
        CreatedDate = DateTime.UtcNow,
        PublishDate = DateTime.UtcNow,
        BreadText = "Test body"
    };
}
