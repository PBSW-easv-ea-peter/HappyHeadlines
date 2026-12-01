using System.Net;
using Messaging.Events;
using PublishService.Shared.External;

namespace PublishService.Shared.HttpClients;

// Calls ArticleService's api/published-articles. The resilience pipeline retries the POST,
// which is safe only because ArticleService is idempotent on DraftId: a retry after a lost
// response finds the article already stored and answers 200 instead of creating a second one.
public class HttpArticleClient(
    HttpClient httpClient,
    ILogger<HttpArticleClient> logger)
    : IArticleClient
{
    public async Task<ArticleStoreResult> StoreAsync(PublishedArticleEvent published)
    {
        var response = await httpClient.PostAsJsonAsync("api/published-articles", published);

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            logger.LogWarning("ArticleService rejected the article for draft {DraftId}", published.DraftId);
            return ArticleStoreResult.Rejected;
        }

        response.EnsureSuccessStatusCode();

        return response.StatusCode == HttpStatusCode.Created
            ? ArticleStoreResult.Created
            : ArticleStoreResult.AlreadyStored;
    }
}
