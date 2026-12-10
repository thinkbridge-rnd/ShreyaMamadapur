using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace QuotesApi;

// Which telemetry exporters run, worked out from configuration only. The connection
// string itself is never stored here, logged or returned.
internal sealed record TelemetryExportSettings(bool AzureMonitorEnabled, bool OtlpEnabled)
{
    public const string AzureMonitorConnectionStringKey = "AzureMonitor:ConnectionString";
    public const string ConnectionStringEnvironmentKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";
    public const string OtlpEnabledKey = "OpenTelemetry:Otlp:Enabled";

    // Azure Monitor is on when a connection string is configured in either place the
    // distro reads: the "AzureMonitor" section or APPLICATIONINSIGHTS_CONNECTION_STRING
    // (an App Service app setting or environment variable).
    //
    // OTLP (Jaeger) is on by default only when Azure Monitor is off, so a deployed app
    // doesn't try to reach a collector that isn't there. Set OpenTelemetry:Otlp:Enabled
    // to true to send spans to both while comparing them locally.
    public static TelemetryExportSettings From(IConfiguration configuration)
    {
        string? connectionString = FirstNonBlank(
            configuration[AzureMonitorConnectionStringKey],
            configuration[ConnectionStringEnvironmentKey]);

        // App Service leaves the reference text in place when it can't resolve a Key
        // Vault reference (missing access, wrong secret URI). Fail with a clear message
        // instead of letting the exporter reject it as a malformed connection string.
        if (connectionString?.TrimStart().StartsWith("@Microsoft.KeyVault(", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new InvalidOperationException(
                "The Application Insights connection string is an unresolved Key Vault reference. " +
                "Check the app's managed identity has the Key Vault Secrets User role and the secret URI is correct.");
        }

        bool azureMonitorEnabled = connectionString is not null;
        bool otlpEnabled = configuration.GetValue<bool?>(OtlpEnabledKey) ?? !azureMonitorEnabled;

        return new TelemetryExportSettings(azureMonitorEnabled, otlpEnabled);
    }

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}

public static class ObservabilityExtensions
{
    // Distributed tracing, plus logs and metrics when Azure Monitor is on.
    //
    // Always registered: the app's own ActivitySource (the QuoteRepository.GetById span)
    // and EF Core instrumentation, which the Azure Monitor distro doesn't add.
    //
    // Azure Monitor on: UseAzureMonitor adds ASP.NET Core and HttpClient instrumentation
    // and the Azure Monitor exporters for traces, metrics and logs. Logs arrive through
    // Serilog's writeToProviders, so they keep their TraceId property and are tied to
    // the request by operation_Id.
    //
    // Azure Monitor off: the app adds the ASP.NET Core and HttpClient instrumentation
    // itself. Adding them in both cases would register them twice.
    //
    // OTLP spans go to a collector (Jaeger locally). The endpoint and protocol come from
    // the "OpenTelemetry" section, so they can be changed with environment variables such
    // as OpenTelemetry__Otlp__Endpoint and OpenTelemetry__Otlp__Protocol ("grpc" or
    // "http/protobuf").
    public static WebApplicationBuilder AddQuotesObservability(this WebApplicationBuilder builder)
    {
        var settings = TelemetryExportSettings.From(builder.Configuration);
        builder.Services.AddSingleton(settings);

        var otel = builder.Configuration.GetSection("OpenTelemetry");
        string serviceName = otel["ServiceName"] ?? "QuotesApi";

        var telemetry = builder.Services.AddOpenTelemetry()
            // Shown as cloud_RoleName in Application Insights and the service in Jaeger.
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(QuotesTelemetry.SourceName)
                    // Records the parameterized SQL only: parameter values are off by default.
                    .AddEntityFrameworkCoreInstrumentation();

                if (!settings.AzureMonitorEnabled)
                {
                    tracing
                        .AddAspNetCoreInstrumentation()
                        .AddHttpClientInstrumentation();
                }

                if (settings.OtlpEnabled)
                {
                    AddOtlpTraceExporter(tracing, otel);
                }
            });

        if (settings.AzureMonitorEnabled)
        {
            // Reads the connection string and any other options from the "AzureMonitor"
            // section or APPLICATIONINSIGHTS_CONNECTION_STRING. Nothing is passed in code.
            telemetry.UseAzureMonitor();
        }

        return builder;
    }

    // Logs which exporters are on, never the connection string.
    public static void LogTelemetryExporters(this WebApplication app)
    {
        var settings = app.Services.GetRequiredService<TelemetryExportSettings>();
        app.Logger.LogInformation(
            "Telemetry exporters: Azure Monitor {AzureMonitorEnabled}, OTLP {OtlpEnabled}",
            settings.AzureMonitorEnabled ? "on" : "off",
            settings.OtlpEnabled ? "on" : "off");
    }

    private static void AddOtlpTraceExporter(TracerProviderBuilder tracing, IConfigurationSection otel)
    {
        string otlpEndpoint = otel["Otlp:Endpoint"] ?? "http://localhost:4317";
        OtlpExportProtocol otlpProtocol = otel["Otlp:Protocol"]?.Trim().ToLowerInvariant() switch
        {
            null or "" or "grpc" => OtlpExportProtocol.Grpc,
            "http/protobuf" or "httpprotobuf" => OtlpExportProtocol.HttpProtobuf,
            var other => throw new InvalidOperationException(
                $"OpenTelemetry:Otlp:Protocol must be 'grpc' or 'http/protobuf', not '{other}'.")
        };

        tracing.AddOtlpExporter(exporter =>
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
        });
    }
}
