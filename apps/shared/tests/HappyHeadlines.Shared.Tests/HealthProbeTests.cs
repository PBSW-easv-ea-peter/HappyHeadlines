using Xunit;
using HappyHeadlines.Observability;

namespace HappyHeadlines.Shared.Tests;

public class HealthProbeTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] values)
        => key => values.FirstOrDefault(v => v.Key == key).Value;

    [Theory]
    [InlineData("http://+:8083", "http://localhost:8083/health/ready")]
    [InlineData("http://*:8081", "http://localhost:8081/health/ready")]
    [InlineData("http://0.0.0.0:8084/", "http://localhost:8084/health/ready")]
    [InlineData("http://[::]:8086", "http://localhost:8086/health/ready")]
    [InlineData("https://+:8443;http://+:8080", "http://localhost:8080/health/ready")]
    public void ResolveReadyUrl_UsesAspNetCoreUrls_WithWildcardReplaced(string urls, string expected)
    {
        Uri url = HealthProbe.ResolveReadyUrl(Env(("ASPNETCORE_URLS", urls)));

        Assert.Equal(expected, url.ToString());
    }

    [Fact]
    public void ResolveReadyUrl_FallsBackToHttpPorts()
    {
        Uri url = HealthProbe.ResolveReadyUrl(Env(("ASPNETCORE_HTTP_PORTS", "5000;5001")));

        Assert.Equal("http://localhost:5000/health/ready", url.ToString());
    }

    [Fact]
    public void ResolveReadyUrl_DefaultsTo8080()
    {
        Uri url = HealthProbe.ResolveReadyUrl(Env());

        Assert.Equal("http://localhost:8080/health/ready", url.ToString());
    }

    [Fact]
    public void ResolveReadyUrl_PrefersUrlsOverHttpPorts()
    {
        Uri url = HealthProbe.ResolveReadyUrl(Env(
            ("ASPNETCORE_URLS", "http://+:8083"),
            ("ASPNETCORE_HTTP_PORTS", "8080")));

        Assert.Equal(8083, url.Port);
    }
}
