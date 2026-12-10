# Day 4 Task 5 · OpenTelemetry tracing

## Setup

The Quotes API uses OpenTelemetry to record ASP.NET Core requests, EF Core queries, and outbound HttpClient calls. The OTLP exporter sends traces to Jaeger over gRPC on port 4317 by default. The existing Serilog request logs include the same trace ID as the corresponding Jaeger trace.

[Program.cs](Program.cs) registers the instrumentation and exporter. [appsettings.json](appsettings.json) sets the default service name, endpoint, and protocol.

```csharp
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
```

[QuotesTelemetry.cs](Extensions/QuotesTelemetry.cs) defines the activity source. [QuoteRepository.cs](Data/QuoteRepository.cs) starts the custom span and adds the quote ID and lookup result as tags.

```csharp
using Activity? activity = QuotesTelemetry.ActivitySource.StartActivity("QuoteRepository.GetById");
activity?.SetTag("quote.id", id);
// The EF Core lookup runs here.
activity?.SetTag("quote.found", quote is not null);
```

## Manual test

1. Start Jaeger with its default all-in-one configuration.
2. In the API terminal, set a local JWT signing key and run `dotnet run --launch-profile http`.
3. From a second terminal, run `Invoke-RestMethod 'http://localhost:5250/api/quotes/2'` if quote 2 exists in your local database.
4. Open the Jaeger UI at `http://localhost:16686`, select **QuotesApi**, and open the latest GET trace.

## Jaeger trace for quote 2

The request returned HTTP 200. The trace shows the HTTP request, the custom `QuoteRepository.GetById` span with `quote.id = 2` and `quote.found = true`, and the nested SQLite query.

![Jaeger trace for GET /api/quotes/2 showing three nested spans and the quote lookup tags](screenshots/jaegar_trace_getQuote_2.png)
