using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HappyHeadlines.Observability;

// Health endpoints shared by every backend service (R-01):
//   /health/live  - the process runs. No dependencies are checked, so a broken database never
//                   gets the container killed and restarted.
//   /health/ready - the service's own dependencies answer. Only checks tagged "ready" run.
// A check registered with failureStatus Degraded still answers 200, so a service that can keep
// working without that dependency (e.g. one article shard down) stays in rotation.
public static class HealthExtensions
{
    public const string ReadyTag = "ready";

    public static IHealthChecksBuilder AddHappyHealthChecks(this WebApplicationBuilder builder)
        => builder.Services.AddHealthChecks();

    public static IHealthChecksBuilder AddPostgres(
        this IHealthChecksBuilder checks,
        string name,
        Func<IServiceProvider, string> connectionString,
        HealthStatus failureStatus = HealthStatus.Unhealthy)
        => checks.Add(new HealthCheckRegistration(
            name,
            sp => new PostgresHealthCheck(connectionString(sp)),
            failureStatus,
            [ReadyTag]));

    public static WebApplication MapHappyHealthEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = HealthResponseWriter.WriteAsync
        });

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(ReadyTag),
            ResponseWriter = HealthResponseWriter.WriteAsync
        });

        return app;
    }
}
