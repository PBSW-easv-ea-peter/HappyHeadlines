using System.Text.RegularExpressions;

namespace HappyHeadlines.Observability;

// Container HEALTHCHECK for chiseled images (R-02, D5): there is no shell or curl, so the image
// runs the app itself with `--healthcheck`, which asks the running instance for /health/ready.
//
// Must be called before WebApplication.CreateBuilder. Building the host would start a second
// instance of the service: bind the same port, start hosted services (e.g. a second RabbitMQ
// consumer taking messages off the queue), seeding and OTel export. The probe only asks.
public static partial class HealthProbe
{
    public const string Argument = "--healthcheck";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public static void ExitIfRequested(string[] args)
    {
        if (!args.Contains(Argument))
        {
            return;
        }

        Environment.Exit(Run(ResolveReadyUrl(Environment.GetEnvironmentVariable)));
    }

    // Same order Kestrel uses: ASPNETCORE_URLS, then ASPNETCORE_HTTP_PORTS, then 8080 (the
    // default in the .NET 8+ images). Wildcard hosts are replaced with localhost.
    public static Uri ResolveReadyUrl(Func<string, string?> environment)
    {
        string? urls = environment("ASPNETCORE_URLS");
        if (!string.IsNullOrWhiteSpace(urls))
        {
            string[] all = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string url = all.FirstOrDefault(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ?? all[0];

            return new Uri(WildcardHost().Replace(url, "://localhost").TrimEnd('/') + "/health/ready");
        }

        string? ports = environment("ASPNETCORE_HTTP_PORTS");
        string port = string.IsNullOrWhiteSpace(ports)
            ? "8080"
            : ports.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];

        return new Uri($"http://localhost:{port}/health/ready");
    }

    private static int Run(Uri url)
    {
        try
        {
            using var client = new HttpClient { Timeout = Timeout };
            using HttpResponseMessage response = client.GetAsync(url).GetAwaiter().GetResult();

            // Written to stdout so it shows up in `docker inspect` under State.Health.Log.
            Console.WriteLine($"{(int)response.StatusCode} {response.Content.ReadAsStringAsync().GetAwaiter().GetResult()}");

            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"unreachable {ex.GetType().Name}");
            return 1;
        }
    }

    [GeneratedRegex(@"://(\+|\*|0\.0\.0\.0|\[::\])")]
    private static partial Regex WildcardHost();
}
