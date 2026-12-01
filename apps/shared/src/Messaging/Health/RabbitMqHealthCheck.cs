using Messaging.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace Messaging.Health;

// Reuses the service's SharedConnection, so a check every 15 s doesn't open a new TCP + AMQP
// connection each time. GetAsync reopens the connection if it has been closed.
public sealed class RabbitMqHealthCheck(SharedConnection connection) : IHealthCheck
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
            IConnection open = await connection.GetAsync(timeout.Token);

            return open.IsOpen
                ? HealthCheckResult.Healthy()
                : new HealthCheckResult(context.Registration.FailureStatus, "Connection closed");
        }
        catch (Exception ex)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, ex.GetType().Name);
        }
    }
}

public static class RabbitMqHealthCheckExtensions
{
    // Tag "ready" matches HealthExtensions.ReadyTag in HappyHeadlines.Observability.
    // Registers a SharedConnection from the service's ConnectionFactory if it hasn't got one.
    public static IHealthChecksBuilder AddRabbitMq(
        this IHealthChecksBuilder checks,
        string name = "rabbitmq",
        HealthStatus failureStatus = HealthStatus.Unhealthy)
    {
        checks.Services.TryAddSingleton(sp => new SharedConnection(sp.GetRequiredService<ConnectionFactory>()));

        return checks.Add(new HealthCheckRegistration(
            name,
            sp => new RabbitMqHealthCheck(sp.GetRequiredService<SharedConnection>()),
            failureStatus,
            ["ready"]));
    }
}
