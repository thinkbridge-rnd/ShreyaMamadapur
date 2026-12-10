using System.Diagnostics;
using Serilog.Context;

namespace QuotesApi;

public static class TraceIdLoggingExtensions
{
    // Adds a TraceId property to every log event written while the request runs, so
    // one request's events can be found together. Uses the W3C trace ID of the current
    // activity, falling back to ASP.NET Core's request ID when no activity exists.
    // Register it before request logging and the endpoints so their events carry it.
    public static IApplicationBuilder UseTraceIdLogContext(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            string traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;

            // Awaiting inside the using keeps the property until the response is done.
            using (LogContext.PushProperty("TraceId", traceId))
            {
                await next(context);
            }
        });
}
