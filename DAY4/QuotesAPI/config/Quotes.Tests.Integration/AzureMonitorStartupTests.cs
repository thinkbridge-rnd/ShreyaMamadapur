using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// Starts the real app with Azure Monitor turned on, to check UseAzureMonitor works
// alongside the app's own tracing setup. Every endpoint in the fake connection string
// points at a closed local port, so nothing leaves the machine. It sets a process-wide
// environment variable, so it runs apart from other tests.
[Collection(nameof(ProcessWideStateCollection))]
public sealed class AzureMonitorStartupTests : IDisposable
{
    private const string StatsbeatDisabledKey = "APPLICATIONINSIGHTS_STATSBEAT_DISABLED";

    // Shaped like a connection string; not a real resource.
    private const string FakeConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;" +
        "IngestionEndpoint=http://127.0.0.1:1/;LiveEndpoint=http://127.0.0.1:1/";

    private readonly string? _originalStatsbeat = Environment.GetEnvironmentVariable(StatsbeatDisabledKey);
    private readonly QuotesApiFactory _factory = new();

    [Fact]
    public async Task WithConnectionString_AppStartsServesRequestsAndUsesAzureMonitorOnly()
    {
        // Arrange: no SDK usage reports to Microsoft from a test run.
        Environment.SetEnvironmentVariable(StatsbeatDisabledKey, "true");
        using var factory = _factory.WithWebHostBuilder(builder => builder
            .UseSetting(TelemetryExportSettings.AzureMonitorConnectionStringKey, FakeConnectionString)
            .UseSetting("AzureMonitor:EnableLiveMetrics", "false")
            .UseSetting("AzureMonitor:DisableOfflineStorage", "true"));

        // Act
        var response = await factory.CreateClient().GetAsync("/api/quotes");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            new TelemetryExportSettings(AzureMonitorEnabled: true, OtlpEnabled: false),
            factory.Services.GetRequiredService<TelemetryExportSettings>());
        Assert.NotNull(factory.Services.GetService<TracerProvider>());
    }

    public void Dispose()
    {
        _factory.Dispose();
        Environment.SetEnvironmentVariable(StatsbeatDisabledKey, _originalStatsbeat);
    }
}
