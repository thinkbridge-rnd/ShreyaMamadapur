/*
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => "Hello World!");

app.Run();
*/

using Microsoft.EntityFrameworkCore;
using QuotesApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure();
builder.Services.AddJwtAuthentication();

var app = builder.Build();

app.UseExceptionHandler();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
    await db.Database.MigrateAsync();
}

// dotnet run -- create-user you@example.com
if (args is [CreateUserCommand.Name, var email])
{
    Environment.ExitCode = await CreateUserCommand.RunAsync(app.Services, email);
    return;
}

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

/*
app.MapGet("/__test/error", IResult () =>
    throw new InvalidOperationException("Test exception"));
*/

app.Run();
