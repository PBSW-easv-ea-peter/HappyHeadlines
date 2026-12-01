using HappyHeadlines.Observability;
using Messaging.Health;
using NewsletterService.Setup;

// Container HEALTHCHECK (--healthcheck) exits here, before a second host is built.
HealthProbe.ExitIfRequested(args);

var builder = WebApplication.CreateBuilder(args);

// Services
builder.Services.AddEmailServices();
builder.Services.AddSubscriberServices();
builder.Services.AddArticleServices();

// Feature toggles (FeatureToggles section), read via IOptionsMonitor so they can change at runtime
builder.ConfigureFeatureToggles();

// Observability from shared/HappyHeadlines.Observability
builder.AddObservability();

// Messaging
builder.ConfigureRabbitMq();

// BG Services
builder.Services.AddNewsletterServices(builder.Configuration);

// Health (R-01): the service only consumes from RabbitMQ, so without it it is Unhealthy.
builder.AddHappyHealthChecks().AddRabbitMq();

var app = builder.Build();

await app.ConfigureExchangesAsync();

app.MapHappyHealthEndpoints();

app.Run();
