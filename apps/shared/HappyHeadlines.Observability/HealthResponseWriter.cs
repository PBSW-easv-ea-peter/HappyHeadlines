using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HappyHeadlines.Observability;

// Compact JSON so it's readable in a terminal, in `docker inspect` and by demo/health-status.sh:
// {"status":"Degraded","checks":{"articledb-eu":"Healthy","articledb-na":"Unhealthy"}}
public static class HealthResponseWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(Format(report));
    }

    public static string Format(HealthReport report)
        => JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString())
        });
}
