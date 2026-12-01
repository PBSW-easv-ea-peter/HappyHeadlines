using HappyHeadlines.Observability;
using Messaging.Health;
using PublishService.Setup;
using PublishService.Shared.Options;

// Container HEALTHCHECK (--healthcheck) exits here, before a second host is built.
HealthProbe.ExitIfRequested(args);

var builder = WebApplication.CreateBuilder(args);

// Load appsettings.{env}.jsonc. Sources added later win, so environment variables are added
// again afterwards - otherwise the file would override e.g. RabbitMQ__HostName from compose.
builder.Configuration
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.jsonc", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

// OpenAPI
builder.ConfigureOpenApi();

// RabbitMQ
builder.ConfigureRabbitMq();

// Observability
builder.AddObservability();

// Cors
builder.ConfigureCors();

// Local Services
builder.AddLocalServices();
builder.Services.AddEndpoints(typeof(Program).Assembly);

// Health (R-01): RabbitMQ down is Degraded, not Unhealthy - the sync variant still publishes
// without it, and a restart would not bring the broker back but would reset the in-memory
// publish mode to Async. Readiness deliberately doesn't depend on the mode.
// DraftService, ProfanityService and ArticleService are left out - checking them would
// cascade their failures into this service.
builder.AddHappyHealthChecks().AddRabbitMq(failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded);

var app = builder.Build();

app.UseOpenApi();
app.UseCors(CorsPolicies.AllowWebApp);

app.MapEndpoints();
app.MapHappyHealthEndpoints();

app.Run();
