using Microsoft.Data.Sqlite;

namespace Quotes.Tests.Integration;

// Runs Program's real entry point with `create-user` arguments. WebApplicationFactory
// always starts the app with no arguments, so this is the only test of the dispatch in
// Program.cs. It changes process-wide state (current directory, Console.Error,
// Environment.ExitCode), so it must not run alongside other tests.
[CollectionDefinition(nameof(ProcessWideStateCollection), DisableParallelization = true)]
public sealed class ProcessWideStateCollection;

[Collection(nameof(ProcessWideStateCollection))]
public sealed class ProgramEntryPointTests : IDisposable
{
    private readonly string _workDir = Directory.CreateTempSubdirectory("quotes-cli-").FullName;
    private readonly string _originalDir = Environment.CurrentDirectory;
    private readonly TextWriter _originalError = Console.Error;
    private readonly StringWriter _error = new();

    [Fact]
    public async Task CreateUserArguments_RunTheCommandAndExitWithoutStartingTheServer()
    {
        // Arrange: the app uses "Data Source=quotes.db", relative to the current directory.
        Environment.CurrentDirectory = _workDir;
        Console.SetError(_error);
        var main = typeof(Program).Assembly.EntryPoint!;

        // Act: an invalid email fails before the password prompt, so no console input is needed.
        // If the dispatch broke, Main would go on to app.Run() and never return.
        var run = Task.Run(() => main.Invoke(null, [new[] { "create-user", "not-an-email" }]));
        await run.WaitAsync(TimeSpan.FromSeconds(60));

        // Assert
        Assert.Equal(1, Environment.ExitCode);
        Assert.Equal("Enter a valid email address.", _error.ToString().Trim());
        // Startup migrated the CLI's database before dispatching, so the command has a schema.
        Assert.True(File.Exists(Path.Combine(_workDir, "quotes.db")));
    }

    public void Dispose()
    {
        Environment.ExitCode = 0;
        Console.SetError(_originalError);
        Environment.CurrentDirectory = _originalDir;
        SqliteConnection.ClearAllPools();
        Directory.Delete(_workDir, recursive: true);
        _error.Dispose();
    }
}
