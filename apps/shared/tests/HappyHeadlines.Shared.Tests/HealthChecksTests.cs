using Xunit;
using HappyHeadlines.Observability;
using Messaging.Connections;
using Messaging.Health;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;
using RabbitMQ.Client;

namespace HappyHeadlines.Shared.Tests;

public class HealthChecksTests
{
    private static HealthCheckContext Context(IHealthCheck check, HealthStatus failureStatus)
        => new() { Registration = new HealthCheckRegistration("test", check, failureStatus, null) };

    [Fact]
    public void Format_WritesOverallStatusAndEachCheck()
    {
        var report = new HealthReport(
            new Dictionary<string, HealthReportEntry>
            {
                ["articledb-eu"] = new(HealthStatus.Healthy, null, TimeSpan.Zero, null, null),
                ["articledb-na"] = new(HealthStatus.Degraded, "NpgsqlException", TimeSpan.Zero, null, null)
            },
            TimeSpan.Zero);

        string json = HealthResponseWriter.Format(report);

        Assert.Equal(
            """{"status":"Degraded","checks":{"articledb-eu":"Healthy","articledb-na":"Degraded"}}""",
            json);
    }

    [Fact]
    public async Task RabbitMq_OpenConnection_IsHealthy()
    {
        var connection = new Mock<IConnection>();
        connection.Setup(c => c.IsOpen).Returns(true);
        var factory = new Mock<IConnectionFactory>();
        factory.Setup(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);

        var check = new RabbitMqHealthCheck(new SharedConnection(factory.Object));

        HealthCheckResult result = await check.CheckHealthAsync(Context(check, HealthStatus.Unhealthy));

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Theory]
    [InlineData(HealthStatus.Unhealthy)]
    [InlineData(HealthStatus.Degraded)]
    public async Task RabbitMq_BrokerUnreachable_ReturnsRegisteredFailureStatus(HealthStatus failureStatus)
    {
        var factory = new Mock<IConnectionFactory>();
        factory.Setup(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker down"));

        var check = new RabbitMqHealthCheck(new SharedConnection(factory.Object));

        HealthCheckResult result = await check.CheckHealthAsync(Context(check, failureStatus));

        Assert.Equal(failureStatus, result.Status);
        Assert.Equal(nameof(InvalidOperationException), result.Description);
    }

    [Fact]
    public async Task Postgres_Unreachable_ReturnsRegisteredFailureStatus()
    {
        // Port 1 on loopback: refused immediately, no real database needed.
        var check = new PostgresHealthCheck("Host=127.0.0.1;Port=1;Username=x;Password=x;Timeout=2");

        HealthCheckResult result = await check.CheckHealthAsync(Context(check, HealthStatus.Degraded));

        Assert.Equal(HealthStatus.Degraded, result.Status);
    }
}
