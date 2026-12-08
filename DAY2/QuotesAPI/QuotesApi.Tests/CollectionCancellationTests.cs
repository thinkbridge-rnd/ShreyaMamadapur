using System.Data.Common;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi;

public sealed class CollectionCancellationTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task CancellingAddItemRequestStopsTheDatabaseWriteAndReturns499()
    {
        var gate = new InsertGate();
        var recorder = new StatusRecorder();

        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options => options
                    .UseSqlite($"Data Source={_dbPath}")
                    .AddInterceptors(gate));

                // Outermost middleware: records the status the server finished with.
                services.AddSingleton<IStartupFilter>(recorder);
            }));
        var client = factory.CreateClient();

        var quote = await (await client.PostAsJsonAsync(
                "/api/quotes", new { author = "Shreya", text = "Start small." }))
            .Content.ReadFromJsonAsync<IdDto>();
        var collection = await (await client.PostAsJsonAsync(
                "/api/collections", new { name = "My favorites", ownerId = "shreya" }))
            .Content.ReadFromJsonAsync<IdDto>();

        // Only record the status of the request we are about to cancel.
        var serverStatus = recorder.Reset();

        // From now on, the INSERT into CollectionItems blocks until its token is cancelled.
        gate.Arm();

        using var cts = new CancellationTokenSource();
        var request = client.PostAsJsonAsync(
            $"/api/collections/{collection!.Id}/items", new { quoteId = quote!.Id }, cts.Token);

        // Wait until the request is inside EF Core, about to write to the database.
        await gate.Entered.Task.WaitAsync(Timeout);
        Assert.False(request.IsCompleted);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        // The cancellation reached the EF Core command: the blocked INSERT was cancelled,
        // not left to finish (without the token, the delay runs out and this is false).
        Assert.True(await gate.Cancelled.Task.WaitAsync(Timeout));

        // The server finished the aborted request with 499 Client Closed Request.
        Assert.Equal(StatusCodes.Status499ClientClosedRequest,
            await serverStatus.Task.WaitAsync(Timeout));

        // And the operation did not complete: nothing was saved.
        using var scope = factory.Services.CreateScope();
        var saved = await scope.ServiceProvider
            .GetRequiredService<ICollectionRepository>()
            .GetByIdAsync(collection.Id, CancellationToken.None);
        Assert.Empty(saved!.Items);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            File.Delete(file);
        }
    }

    // Blocks the CollectionItems INSERT and reports whether its token was cancelled.
    private sealed class InsertGate : DbCommandInterceptor
    {
        private volatile bool _armed;

        public TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Cancelled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm() => _armed = true;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_armed && command.CommandText.Contains("INSERT INTO \"CollectionItems\""))
            {
                Entered.TrySetResult();
                try
                {
                    // Long enough that the test times out if the token never fires.
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                    Cancelled.TrySetResult(false);
                }
                catch (OperationCanceledException)
                {
                    Cancelled.TrySetResult(true);
                    throw;
                }
            }

            return result;
        }
    }

    private sealed class StatusRecorder : IStartupFilter
    {
        private TaskCompletionSource<int> _status = new();

        public TaskCompletionSource<int> Reset() =>
            _status = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (HttpContext context, RequestDelegate nextMiddleware) =>
            {
                try
                {
                    await nextMiddleware(context);
                }
                finally
                {
                    _status.TrySetResult(context.Response.StatusCode);
                }
            });
            next(app);
        };
    }

    private sealed record IdDto(int Id);
}
