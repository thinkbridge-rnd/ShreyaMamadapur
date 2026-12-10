# Day 4 Task 6 — Quotes API with Application Insights

**Azure verification: pending.** The 183 local tests passed. No Azure subscription was available, so telemetry ingestion, the KQL query against live data, and the POST /api/quotes email alert remain unverified.


The Quotes API sends traces, logs and metrics to a workspace-based Application Insights resource when a connection string is configured. Without one, it works as in Task 5 and sends traces to Jaeger over OTLP. Serilog JSON logging, the `TraceId` log property, the existing OpenTelemetry instrumentation and the `QuoteRepository.GetById` custom span are unchanged.

> Every value in angle brackets, such as `<key-vault-name>`, is a placeholder. The connection string is never stored in this repository, in `appsettings*.json` or in logs.

## How telemetry is wired

Package: [`Azure.Monitor.OpenTelemetry.AspNetCore`](https://www.nuget.org/packages/Azure.Monitor.OpenTelemetry.AspNetCore) **1.6.0**, the Azure Monitor OpenTelemetry distro. There is no `Microsoft.Azure.Monitor.OpenTelemetry.AspNetCore` package on nuget.org. Version 1.6.0 requires OpenTelemetry 1.15 or later, so it works with the project's existing 1.21.0 packages.

All setup is in [Extensions/ObservabilityExtensions.cs](Extensions/ObservabilityExtensions.cs). `Program.cs` calls `builder.AddQuotesObservability()`.

| | No connection string (local default) | Connection string configured |
|---|---|---|
| `QuotesApi` ActivitySource (custom span) | ✔ | ✔ |
| EF Core instrumentation | ✔ | ✔ |
| ASP.NET Core and HttpClient instrumentation | Added by the app | Added by `UseAzureMonitor()` only, never twice |
| OTLP exporter (Jaeger) | On | Off. Turn it on with `OpenTelemetry__Otlp__Enabled=true` to export to both. |
| Azure Monitor traces, logs and metrics | Off | On |

The app looks for the connection string in two places, the same ones the distro reads:

- `APPLICATIONINSIGHTS_CONNECTION_STRING`, as an environment variable or App Service app setting. Use this one in Azure.
- `AzureMonitor:ConnectionString`, set with the environment variable `AzureMonitor__ConnectionString`.

Serilog is registered with `writeToProviders: true`, so every Serilog event also reaches the OpenTelemetry log exporter. Logs arrive in the `traces` table with the request's `operation_Id`. The Serilog `TraceId` property is kept in `customDimensions`. At startup the app logs `Telemetry exporters: Azure Monitor on|off, OTLP on|off`. That line never includes the connection string.

If App Service cannot resolve the Key Vault reference, the setting still holds the literal `@Microsoft.KeyVault(...)` text. In that case the app stops at startup with a message that points to the identity and secret URI. The message doesn't include the value.

### Setup snippet

This is the core of the change, ready to paste into the exercise:

```csharp
// Program.cs
builder.Services.AddSerilog((services, logger) => logger
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext(),
    writeToProviders: true);   // lets Serilog events reach the Azure Monitor log exporter

builder.AddQuotesObservability();

// Extensions/ObservabilityExtensions.cs (abridged)
var settings = TelemetryExportSettings.From(builder.Configuration); // connection string present?

var telemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(serviceName))   // cloud_RoleName
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(QuotesTelemetry.SourceName)        // custom span
            .AddEntityFrameworkCoreInstrumentation();     // not part of the distro

        if (!settings.AzureMonitorEnabled)                // the distro adds these itself
        {
            tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation();
        }

        if (settings.OtlpEnabled)                         // Jaeger; default = !AzureMonitorEnabled
        {
            tracing.AddOtlpExporter(/* endpoint and protocol from "OpenTelemetry:Otlp" */);
        }
    });

if (settings.AzureMonitorEnabled)
{
    // Reads APPLICATIONINSIGHTS_CONNECTION_STRING or the "AzureMonitor" section.
    telemetry.UseAzureMonitor();
}
```

## Azure setup

Resources, all in one resource group and region:

| Resource | Placeholder | Billing |
|---|---|---|
| Resource group | `<resource-group>` | Free |
| Log Analytics workspace | `<workspace-name>` | Pay per GB ingested. A small free allowance applies. |
| Application Insights (workspace-based) | `<app-insights-name>` | Billed through the workspace |
| Key Vault (Azure RBAC permission model) | `<key-vault-name>` | Per secret operation (cents) |
| App Service (existing web app) | `<web-app-name>` | Existing plan |
| Action group (email) | `<action-group-name>` | Email is free up to the monthly limit |
| Log search alert rule | `<alert-name>` | About USD 1.50 per month at a 5-minute frequency |

Role assignments:

| Who | Role | Scope | Why |
|---|---|---|---|
| You | Key Vault Secrets Officer | The vault | Write the secret |
| Web app's system-assigned managed identity | Key Vault Secrets User | The vault | Read the secret through the Key Vault reference |

PowerShell with Azure CLI. These commands send no secret to the terminal: the connection string goes straight from one `az` command into a variable and then into Key Vault.

```powershell
$rg = "<resource-group>"; $loc = "<region>"; $law = "<workspace-name>"; $appi = "<app-insights-name>"
$kv = "<key-vault-name>"; $app = "<web-app-name>"; $secret = "ApplicationInsights-ConnectionString"

az group create -n $rg -l $loc --output none
az monitor log-analytics workspace create -g $rg -n $law -l $loc --output none
$lawId = az monitor log-analytics workspace show -g $rg -n $law --query id -o tsv
az monitor app-insights component create -g $rg -a $appi -l $loc --kind web --application-type web --workspace $lawId --output none

az keyvault create -g $rg -n $kv -l $loc --enable-rbac-authorization true --output none
$kvId = az keyvault show -n $kv --query id -o tsv
$me = az ad signed-in-user show --query id -o tsv
az role assignment create --assignee-object-id $me --assignee-principal-type User --role "Key Vault Secrets Officer" --scope $kvId --output none

# The connection string goes into a variable, not the screen, and is removed right after.
$cs = az monitor app-insights component show -g $rg -a $appi --query connectionString -o tsv
az keyvault secret set --vault-name $kv --name $secret --value $cs --output none
Remove-Variable cs
```

### App Service: Key Vault reference and managed identity

```powershell
$principalId = az webapp identity assign -g $rg -n $app --query principalId -o tsv
az role assignment create --assignee-object-id $principalId --assignee-principal-type ServicePrincipal --role "Key Vault Secrets User" --scope $kvId --output none
az webapp config appsettings set -g $rg -n $app --output none --settings "APPLICATIONINSIGHTS_CONNECTION_STRING=@Microsoft.KeyVault(VaultName=$kv;SecretName=$secret)"
```

The app setting then reads:

```text
APPLICATIONINSIGHTS_CONNECTION_STRING = @Microsoft.KeyVault(VaultName=<key-vault-name>;SecretName=ApplicationInsights-ConnectionString)
```

The reference has no version, so App Service picks up a rotated secret within 24 hours, or on restart. To check that it resolved, go to **Web app → Settings → Environment variables** and look for a green *Key vault Reference* source on the setting. Do **not** also turn on the portal's Application Insights agent (`ApplicationInsightsAgent_EXTENSION_VERSION`). The app already sends telemetry through the distro, and the agent would send it a second time.

### Running locally against Application Insights

Load the secret straight from Key Vault into an environment variable for the current PowerShell session. The command line contains no secret, and the value isn't printed.

```powershell
$env:APPLICATIONINSIGHTS_CONNECTION_STRING = az keyvault secret show --vault-name <key-vault-name> --name ApplicationInsights-ConnectionString --query value -o tsv
dotnet run --launch-profile http
# when finished
Remove-Item Env:APPLICATIONINSIGHTS_CONNECTION_STRING
```

Without that variable, `dotnet run` uses Jaeger as before:

```powershell
docker run -d --name jaeger -p 16686:16686 -p 4317:4317 -p 4318:4318 jaegertracing/all-in-one:latest
```

## Manual verification

1. Run the app with the connection string loaded. The startup log shows `Telemetry exporters: Azure Monitor on, OTLP off`.
2. Log in, then send `POST /api/quotes` and `GET /api/quotes/{id}`. Copy the `TraceId` from the Serilog request completion line (`HTTP POST /api/quotes responded 200 in … ms`).
3. Wait 2–5 minutes for ingestion, then run the queries below in Logs.

### Which Logs view

| Opened from | Tables | Time and ID columns |
|---|---|---|
| **Application Insights resource → Logs** (classic schema) | `requests`, `dependencies`, `traces`, `customMetrics` | `timestamp`, `duration`, `name`, `operation_Id`, `customDimensions` |
| **Log Analytics workspace → Logs** (workspace schema) | `AppRequests`, `AppDependencies`, `AppTraces`, `AppMetrics` | `TimeGenerated`, `DurationMs`, `Name`, `OperationId`, `Properties` |

Both views show the same data. A query written for one view fails in the other.

### Did it arrive? (Application Insights → Logs)

```kusto
union requests, dependencies, traces, customMetrics
| where timestamp > ago(30m)
| where cloud_RoleName == "QuotesApi"
| summarize Items = count() by itemType
```

Expect `request`, `dependency` (EF Core SQL and the custom span), `trace` (Serilog logs) and `customMetric` rows. **Metrics → Server response time** in the portal shows the standard request metrics.

### Correlate a request with its Serilog TraceId

The Serilog `TraceId` is the W3C trace ID, and Application Insights stores it as `operation_Id`.

```kusto
let traceId = "<TraceId from the Serilog log line>";
union requests, dependencies, traces, exceptions
| where timestamp > ago(1h) and operation_Id == traceId
| project timestamp, itemType, name, message, duration, resultCode,
          SerilogTraceId = tostring(customDimensions.TraceId)
| order by timestamp asc
```

The request, its EF Core and `QuoteRepository.GetById` dependencies, and its Serilog logs all come back. On the log rows, `SerilogTraceId` matches `operation_Id`. You can also open the request in **Transaction search** to see the same trace as a timeline.

### Find the request name for the alert

```kusto
requests
| where timestamp > ago(1h)
| summarize Count = count(), AvgMs = avg(duration) by name, operation_Name
```

The OpenTelemetry distro names requests `"{method} {route template}"`. The quote creation request should appear as `POST /api/quotes`. Use the exact name from this result in the alert.

### Slowest 10 requests in the last hour

**Application Insights resource → Logs** (classic schema):

```kusto
requests
| where timestamp > ago(1h)
| top 10 by duration desc
| project timestamp, name, resultCode, duration, success, operation_Id, cloud_RoleName
```

**Log Analytics workspace → Logs** (workspace schema), same result:

```kusto
AppRequests
| where TimeGenerated > ago(1h)
| top 10 by DurationMs desc
| project TimeGenerated, Name, ResultCode, DurationMs, Success, OperationId, AppRoleName
```

## Alert: POST /api/quotes average response time over 500 ms

The standard *Server response time* metric can't be filtered by request name, so this is a **log search alert** on the Application Insights resource. It runs every 5 minutes over a 5-minute window, takes the average `duration` of `POST /api/quotes` requests, and fires when the average exceeds 500 ms. Notifications go to an email action group.

```powershell
$ag = "<action-group-name>"; $alert = "<alert-name>"
az monitor action-group create -g $rg -n $ag --short-name quotesag --action email oncall <your-email-address> --output none
$agId = az monitor action-group show -g $rg -n $ag --query id -o tsv
$appiId = az monitor app-insights component show -g $rg -a $appi --query id -o tsv

az monitor scheduled-query create -g $rg -n $alert --scopes $appiId `
  --condition "avg duration > 500 from 'PostQuotes'" `
  --condition-query PostQuotes="requests | where name == 'POST /api/quotes' | project duration" `
  --window-size 5m --evaluation-frequency 5m --severity 2 `
  --action-groups $agId --description "POST /api/quotes average response time above 500 ms over 5 minutes" --output none
```

Portal equivalent: **Application Insights → Alerts → Create → Alert rule → Custom log search**. Use the query `requests | where name == "POST /api/quotes"`. Set *Measure* to `duration`, *Aggregation type* to Average, *Aggregation granularity* to 5 minutes, *Operator* to Greater than, *Threshold* to 500, and *Frequency* to 5 minutes. Then attach the action group.

### Testing the notification

1. **Action group only:** go to **Monitor → Alerts → Action groups → `<action-group-name>` → Test action group**, then pick a sample type such as *Log search alert*. The test email arrives within a few minutes. The CLI equivalent is `az monitor action-group test-notifications create`.
2. **End to end:** temporarily set the threshold to `1` (`az monitor scheduled-query update -g $rg -n $alert --condition "avg duration > 1 from 'PostQuotes'" --condition-query PostQuotes="requests | where name == 'POST /api/quotes' | project duration"`). Send a few `POST /api/quotes` requests and wait up to 10 minutes for ingestion plus one evaluation. The alert email arrives and the alert shows under **Alerts**. Then set the threshold back to `500`.

## Tests

From the project folder:

```powershell
dotnet test .\Quotes.Tests.Unit\Quotes.Tests.Unit.csproj
dotnet test .\QuotesApi.Tests\QuotesApi.Tests.csproj
dotnet test .\Quotes.Tests.Integration\Quotes.Tests.Integration.csproj
```

All **183** tests pass: 72 unit, 37 API and 74 integration. The new tests are:

- `TelemetryExportSettingsTests` (unit) checks which exporters are on for each configuration. It also checks that an unresolved Key Vault reference stops startup without the message repeating the reference.
- `AzureMonitorStartupTests` (integration) starts the real app with `UseAzureMonitor()` and a fake connection string whose endpoints point at a closed local port. It checks that the app serves requests and that OTLP is off. Nothing leaves the machine.

---

## Earlier: Day 4 Task 2 — test coverage

The Day 3 Quotes API reached **99.32% line coverage**, exceeding the 80% target, with 175 tests across three suites. The combined line total counts each source line once if any suite covered it. The branch audit found **147 of 152 outcomes covered (96.71%)**.

Ten lines remain uncovered. They are in the terminal-specific password input code and the collection-not-found handler for a collection disappearing after the initial lookup. The `create-user` existing-user path was the most important gap closed: successful login tests can leave the code that creates and changes credentials untested.
