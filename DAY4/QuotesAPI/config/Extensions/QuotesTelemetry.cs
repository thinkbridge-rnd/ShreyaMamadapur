using System.Diagnostics;

namespace QuotesApi;

// The app's own ActivitySource for spans that automatic instrumentation doesn't
// create. Program.cs registers it with AddSource(QuotesTelemetry.SourceName); spans
// started from an unregistered source are never recorded or exported.
//
// Tags must stay safe: IDs, counts and outcomes only. Never quote text, authors,
// emails, passwords, tokens or other personal information.
public static class QuotesTelemetry
{
    public const string SourceName = "QuotesApi";

    public static readonly ActivitySource ActivitySource = new(SourceName);
}
