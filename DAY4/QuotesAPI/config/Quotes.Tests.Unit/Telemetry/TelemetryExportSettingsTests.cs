using Microsoft.Extensions.Configuration;

namespace Quotes.Tests.Unit.Telemetry;

public sealed class TelemetryExportSettingsTests
{
    // Shaped like a connection string; not a real resource.
    private const string FakeConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://example.invalid/";

    [Fact]
    public void NoConnectionString_UsesOtlpOnly()
    {
        // Arrange
        var configuration = Build();

        // Act
        var settings = TelemetryExportSettings.From(configuration);

        // Assert: the local Jaeger setup keeps working without Azure.
        settings.Should().Be(new TelemetryExportSettings(AzureMonitorEnabled: false, OtlpEnabled: true));
    }

    [Theory]
    [InlineData(TelemetryExportSettings.AzureMonitorConnectionStringKey)]
    [InlineData(TelemetryExportSettings.ConnectionStringEnvironmentKey)]
    public void ConnectionStringInEitherKey_UsesAzureMonitorAndTurnsOtlpOff(string key)
    {
        // Arrange
        var configuration = Build((key, FakeConnectionString));

        // Act
        var settings = TelemetryExportSettings.From(configuration);

        // Assert
        settings.Should().Be(new TelemetryExportSettings(AzureMonitorEnabled: true, OtlpEnabled: false));
    }

    [Fact]
    public void BlankConnectionString_IsTreatedAsNotConfigured()
    {
        // Arrange
        var configuration = Build((TelemetryExportSettings.AzureMonitorConnectionStringKey, "  "));

        // Act
        var settings = TelemetryExportSettings.From(configuration);

        // Assert
        settings.AzureMonitorEnabled.Should().BeFalse();
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void OtlpEnabledSetting_OverridesTheDefault(string value, bool expected)
    {
        // Arrange
        var configuration = Build(
            (TelemetryExportSettings.ConnectionStringEnvironmentKey, FakeConnectionString),
            (TelemetryExportSettings.OtlpEnabledKey, value));

        // Act
        var settings = TelemetryExportSettings.From(configuration);

        // Assert
        settings.AzureMonitorEnabled.Should().BeTrue();
        settings.OtlpEnabled.Should().Be(expected);
    }

    [Fact]
    public void UnresolvedKeyVaultReference_FailsWithoutEchoingTheValue()
    {
        // Arrange: App Service leaves the reference text in place when it can't resolve it.
        const string reference = "@Microsoft.KeyVault(SecretUri=https://kv-example.vault.azure.net/secrets/name/)";
        var configuration = Build((TelemetryExportSettings.ConnectionStringEnvironmentKey, reference));

        // Act
        var act = () => TelemetryExportSettings.From(configuration);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("unresolved Key Vault reference")
            .And.NotContain("vault.azure.net");
    }

    private static IConfiguration Build(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();
}
