/*
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => "Hello World!");

app.Run();
*/

using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using QuotesApi;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog replaces the default console, debug and event log providers. Levels and
// sinks come from the "Serilog" section of appsettings*.json. writeToProviders still
// passes events to any provider added later, such as the tests' log capture.
builder.Logging.ClearProviders();
builder.Services.AddSerilog((services, logger) => logger
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext(),
    writeToProviders: true);

// Distributed tracing. Spans go to an OTLP collector (Jaeger locally). The endpoint and
// protocol come from the "OpenTelemetry" section, so they can be changed with
// environment variables such as OpenTelemetry__Otlp__Endpoint and
// OpenTelemetry__Otlp__Protocol ("grpc" or "http/protobuf").
var otel = builder.Configuration.GetSection("OpenTelemetry");
string serviceName = otel["ServiceName"] ?? "QuotesApi";
string otlpEndpoint = otel["Otlp:Endpoint"] ?? "http://localhost:4317";
OtlpExportProtocol otlpProtocol = otel["Otlp:Protocol"]?.Trim().ToLowerInvariant() switch
{
    null or "" or "grpc" => OtlpExportProtocol.Grpc,
    "http/protobuf" or "httpprotobuf" => OtlpExportProtocol.HttpProtobuf,
    var other => throw new InvalidOperationException(
        $"OpenTelemetry:Otlp:Protocol must be 'grpc' or 'http/protobuf', not '{other}'.")
};

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(serviceName))
    .WithTracing(tracing => tracing
        .AddSource(QuotesTelemetry.SourceName)
        .AddAspNetCoreInstrumentation()
        // Records the parameterized SQL only: parameter values are off by default.
        .AddEntityFrameworkCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter(exporter =>
        {
            exporter.Protocol = otlpProtocol;

            // With an endpoint set in code, the HTTP exporter posts to it unchanged,
            // so add the standard traces path to a bare collector address.
            var endpoint = new Uri(otlpEndpoint);
            if (otlpProtocol == OtlpExportProtocol.HttpProtobuf && endpoint.AbsolutePath == "/")
            {
                endpoint = new Uri(endpoint, "v1/traces");
            }

            exporter.Endpoint = endpoint;
        }));

builder.Services.AddInfrastructure();
builder.Services.AddJwtAuthentication();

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
