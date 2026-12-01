using PublishService.Shared;

namespace PublishService.Features.Admin;

// R-05: switch between sync and async publishing at runtime, without a restart.
//   curl localhost:8084/admin/publish-mode
//   curl -X PUT localhost:8084/admin/publish-mode/sync
// No authentication - acceptable for the demo only. In a real system this belongs behind
// auth or in a feature-flag service, and not on the public port.
public class PublishModeEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/admin/publish-mode");

        group.MapGet("", (PublishModeState state) =>
            Results.Ok(new { mode = state.Current.ToString() }));

        group.MapPut("{mode}", (string mode, PublishModeState state, ILogger<PublishModeEndpoint> logger) =>
        {
            if (!Enum.TryParse(mode, ignoreCase: true, out PublishMode requested)
                || !Enum.IsDefined(requested))
            {
                return Results.BadRequest("Mode must be 'sync' or 'async'.");
            }

            PublishMode previous = state.Set(requested);

            // Warning, so the switch stands out in the logs during a load test.
            logger.LogWarning("Publish mode switched from {PreviousMode} to {PublishMode}", previous, requested);

            return Results.Ok(new { mode = requested.ToString(), previous = previous.ToString() });
        });
    }
}
