using LegacyShop.Api;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<ShopDb>(options =>
    options.UseSqlite("Data Source=shop.db"));

builder.Services.AddScoped<OrderService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDb>();
    await db.Database.EnsureCreatedAsync();
}

app.MapPost("/api/orders", (
    OrderRequest request,
    OrderService service,
    CancellationToken cancellationToken) =>
    service.CreateOrder(request, cancellationToken));

app.Run();

public partial class Program { }