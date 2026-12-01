using System.Net.Sockets;
using ArticleService.Publishing;
using Messaging.Events;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace ArticleService.Controllers;

// Sync publish variant (R-04, D9): PublishService posts the same PublishedArticleEvent that the
// async variant puts on the queue, and waits for the answer. Same write as the queue consumer.
// Idempotent on DraftId, so PublishService may retry the POST safely.
// Internal endpoint without authentication - acceptable for the demo, not for a real system.
[ApiController]
[Route("api/published-articles")]
public class PublishedArticlesController(
    PublishedArticleWriter writer,
    ILogger<PublishedArticlesController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Store(PublishedArticleEvent published, CancellationToken cancellationToken)
    {
        try
        {
            Guid? articleId = await writer.StoreAsync(published, cancellationToken);

            return articleId is Guid id
                ? Created($"/api/articles/{published.Location.ToUpperInvariant()}/{id}", new { id })
                : Ok(new { alreadyStored = true });
        }
        catch (ArgumentException ex)
        {
            // Unknown location or section - the message only names the location/section.
            return BadRequest(ex.Message);
        }
        catch (Exception ex) when (IsShardFailure(ex))
        {
            logger.LogWarning("Could not store article for draft {DraftId}. Reason: {Reason}",
                published.DraftId, ex.GetType().Name);
            return Problem("The article shard is unavailable. Please try again.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static bool IsShardFailure(Exception ex) =>
        ex is BrokenCircuitException or TimeoutRejectedException or NpgsqlException or SocketException;
}
