namespace PublishService.Shared;

// How a published article reaches ArticleService (spm 1):
//   Async - PublishedArticleEvent on the queue; ArticleService stores it later (202 Accepted)
//   Sync  - POST to ArticleService and wait until it is stored (201 Created)
public enum PublishMode
{
    Async,
    Sync
}

// Ops toggle (R-05, D1), switched at runtime through /admin/publish-mode. Held in memory, so:
//   - it resets to Async when the service restarts
//   - it only reaches the instance that got the request, which is why the prod stack runs
//     PublishService with replicas: 1
// Registered as a singleton.
public sealed class PublishModeState
{
    private volatile PublishMode _current = PublishMode.Async;

    public PublishMode Current => _current;

    // Returns the previous mode.
    public PublishMode Set(PublishMode mode)
    {
        PublishMode previous = _current;
        _current = mode;
        return previous;
    }
}
