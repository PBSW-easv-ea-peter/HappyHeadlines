using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace HappyHeadlines.Observability;

// Opens a connection and runs `select 1`. A custom check instead of AspNetCore.HealthChecks.NpgSql,
// because that package brings its own Npgsql version and the services are pinned to Npgsql 8.
public sealed class PostgresHealthCheck(string connectionString) : IHealthCheck
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(timeout.Token);

            await using var command = new NpgsqlCommand("select 1", connection);
            await command.ExecuteScalarAsync(timeout.Token);

            return HealthCheckResult.Healthy();
        }
        catch (Exception ex)
        {
            // Exception type only - the message can contain host names (docs/logging.md).
            return new HealthCheckResult(context.Registration.FailureStatus, ex.GetType().Name);
        }
    }
}
