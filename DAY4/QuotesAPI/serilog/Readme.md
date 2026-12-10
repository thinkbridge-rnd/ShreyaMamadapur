# Day 4 Task 4 · Serilog with correlation IDs

## Setup

The API uses `Serilog.AspNetCore` and `Serilog.Sinks.Console` to write structured JSON logs. Message templates such as `"Returning quote {QuoteId} with {StatusCode}"` make `QuoteId` and `StatusCode` separate JSON fields.

[Program.cs](Program.cs) wires Serilog into ASP.NET Core and enables request logging.

```csharp
builder.Logging.ClearProviders();
builder.Services.AddSerilog((services, logger) => logger
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext(),
    writeToProviders: true);

// Register correlation before request logging and the endpoints.
app.UseTraceIdLogContext();
app.UseSerilogRequestLogging();
```

The [correlation middleware](Extensions/TraceIdLoggingExtensions.cs) keeps the property available until the request completes.

```csharp
app.Use(async (context, next) =>
{
    string traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
    using (LogContext.PushProperty("TraceId", traceId))
    {
        await next(context);
    }
});
```

[appsettings.json](appsettings.json) configures compact JSON console output, sets the default level to Information, and sets ASP.NET Core and EF database command logs to Warning. [appsettings.Development.json](appsettings.Development.json) enables Debug for EF database commands locally.

## Manual test

Run the API from this folder with a local `Jwt__SigningKey` set in the same PowerShell session.

```powershell
dotnet run --launch-profile http
```

In a second terminal, fetch an existing quote using the HTTP port printed by the API. This example uses quote 2, which I created in my local database.

```powershell
Invoke-RestMethod http://localhost:5250/api/quotes/2
```

## Five log lines for quote 2

My request returned HTTP 200 in about 49.5 ms. The five events share `TraceId` `8d52093c51dafab683e840dcb95960bb`.

```jsonl
{"@t":"2026-12-10T07:35:00.9562872Z","@mt":"Closing data reader to '{database}' on server '{server}'.","@tr":"8d52093c51dafab683e840dcb95960bb","@sp":"f68afc404e2af8cb","@l":"Debug","database":"main","server":"D:\\Company\\ThinkSchool\\day-4\\serilog\\quotes.db","EventId":{"Id":20301,"Name":"Microsoft.EntityFrameworkCore.Database.Command.DataReaderClosing"},"SourceContext":"Microsoft.EntityFrameworkCore.Database.Command","RequestId":"0HNQMHVI8097G:00000001","RequestPath":"/api/quotes/2","ConnectionId":"0HNQMHVI8097G","TraceId":"8d52093c51dafab683e840dcb95960bb"}
{"@t":"2026-12-10T07:35:00.9566878Z","@mt":"A data reader for '{database}' on server '{server}' is being disposed after spending {elapsed}ms reading results.","@tr":"8d52093c51dafab683e840dcb95960bb","@sp":"f68afc404e2af8cb","@l":"Debug","database":"main","server":"D:\\Company\\ThinkSchool\\day-4\\serilog\\quotes.db","EventId":{"Id":20300,"Name":"Microsoft.EntityFrameworkCore.Database.Command.DataReaderDisposing"},"SourceContext":"Microsoft.EntityFrameworkCore.Database.Command","elapsed":0,"RequestId":"0HNQMHVI8097G:00000001","RequestPath":"/api/quotes/2","ConnectionId":"0HNQMHVI8097G","TraceId":"8d52093c51dafab683e840dcb95960bb"}
{"@t":"2026-12-10T07:35:00.9571734Z","@mt":"Loaded quote {QuoteId} in {ElapsedMs:0.0} ms","@tr":"8d52093c51dafab683e840dcb95960bb","@sp":"f68afc404e2af8cb","@r":["38.4"],"QuoteId":2,"ElapsedMs":38.4345,"SourceContext":"QuotesApi.QuoteRepository","RequestId":"0HNQMHVI8097G:00000001","RequestPath":"/api/quotes/2","ConnectionId":"0HNQMHVI8097G","TraceId":"8d52093c51dafab683e840dcb95960bb"}
{"@t":"2026-12-10T07:35:00.9574822Z","@mt":"Returning quote {QuoteId} with {StatusCode}","@tr":"8d52093c51dafab683e840dcb95960bb","@sp":"f68afc404e2af8cb","QuoteId":2,"StatusCode":200,"SourceContext":"QuotesApi.QuoteEndpoints","RequestId":"0HNQMHVI8097G:00000001","RequestPath":"/api/quotes/2","ConnectionId":"0HNQMHVI8097G","TraceId":"8d52093c51dafab683e840dcb95960bb"}
{"@t":"2026-12-10T07:35:00.9579706Z","@mt":"HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms","@tr":"8d52093c51dafab683e840dcb95960bb","@sp":"f68afc404e2af8cb","@r":["49.4675"],"RequestMethod":"GET","StatusCode":200,"Elapsed":49.4675,"SourceContext":"Serilog.AspNetCore.RequestLoggingMiddleware","RequestId":"0HNQMHVI8097G:00000001","RequestPath":"/api/quotes/2","ConnectionId":"0HNQMHVI8097G","TraceId":"8d52093c51dafab683e840dcb95960bb"}
```
