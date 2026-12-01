using Messaging.Events;

namespace PublishService.Shared.External;

public enum ArticleStoreResult
{
    Created,
    AlreadyStored,
    // ArticleService refused the article (400), e.g. unknown location or section.
    Rejected
}

public interface IArticleClient
{
    // Sync publish variant: stores the article in ArticleService and waits for the answer.
    // Throws on transport failures and 5xx after the resilience pipeline has given up.
    Task<ArticleStoreResult> StoreAsync(PublishedArticleEvent published);
}
