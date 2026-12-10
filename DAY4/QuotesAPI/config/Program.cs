/*
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => "Hello World!");

app.Run();
*/

using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using QuotesApi;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog replaces the default console, debug and event log providers. Levels and
// sinks come from the "Serilog" section of appsettings*.json. writeToProviders still
// passes events to any provider added later, such as the tests' log capture and the
// Azure Monitor log exporter.
builder.Logging.ClearProviders();
builder.Services.AddSerilog((services, logger) => logger
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext(),
    writeToProviders: true);

// Tracing to Jaeger (OTLP) locally, and traces, logs and metrics to Application
// Insights when a connection string is configured. See ObservabilityExtensions.
builder.AddQuotesObservability();

builder.Services.AddInfrastructure();
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthPolicies.CanEditQuotes, policy =>
        policy.RequireClaim("scope", "quotes.write"));

    // Resource-based: checked in the delete endpoint with the loaded quote as the resource.
    options.AddPolicy(AuthPolicies.CanDeleteOwnQuotes, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new QuoteOwnerRequirement()));

    // Resource-based: checked in the collection item endpoints with the loaded collection.
    options.AddPolicy(AuthPolicies.CanEditOwnCollections, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new CollectionOwnerRequirement()));
});
builder.Services.AddSingleton<IAuthorizationHandler, QuoteOwnerAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, CollectionOwnerAuthorizationHandler>();

var app = builder.Build();

// First, so the request completion event, unhandled exception logs and endpoint
// logs all carry the same TraceId.
app.UseTraceIdLogContext();
app.UseExceptionHandler();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
    await db.Database.MigrateAsync();
}

// dotnet run -- create-user you@example.com
if (args is [CreateUserCommand.Name, var email])
{
    Environment.ExitCode = await CreateUserCommand.RunAsync(app.Services, email);
    return;
}

app.LogTelemetryExporters();

// One "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed} ms"
// event per request. It logs the path only: no query string, headers or body.
app.UseSerilogRequestLogging();

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

/*
app.MapGet("/__test/error", IResult () =>
    throw new InvalidOperationException("Test exception"));
*/

app.Run();
