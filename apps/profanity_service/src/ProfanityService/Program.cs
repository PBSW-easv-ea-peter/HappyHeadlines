using HappyHeadlines.Observability;
using ProfanityService.Checking;
using ProfanityService.Repositories;

// Container HEALTHCHECK (--healthcheck) exits here, before a second host is built.
HealthProbe.ExitIfRequested(args);

var builder = WebApplication.CreateBuilder(args);

// OpenAPI
builder.Services.AddOpenApi();

// Swagger
builder.Services.AddSwaggerGen();

if (builder.Environment.IsProduction())
{
    if (string.IsNullOrWhiteSpace(
            builder.Configuration["POSTGRES_DB_PWD"]))
    {
        throw new InvalidOperationException(
            "POSTGRES_DB_PWD must be configured in Production.");
    }
}
else
{
    builder.Configuration["POSTGRES_DB_PWD"] = "Postgres1234";
}

builder.AddObservability();


builder.Services.AddControllers();
builder.Services.AddScoped<IProfanityRepository, ProfanityRepository>();
builder.Services.AddScoped<IProfanityChecker, ProfanityChecker>();

// Health (R-01): without its database the service can do nothing, so Unhealthy.
builder.AddHappyHealthChecks()
    .AddPostgres("profanitydb", sp =>
    {
        var config = sp.GetRequiredService<IConfiguration>();
        return new Npgsql.NpgsqlConnectionStringBuilder(config.GetConnectionString("ProfanityDatabase"))
        {
            Password = config["POSTGRES_DB_PWD"]
        }.ConnectionString;
    });

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.MapHappyHealthEndpoints();

app.Run();
