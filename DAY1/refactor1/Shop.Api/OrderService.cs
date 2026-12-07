namespace LegacyShop.Api;

public sealed class OrderService
{
    private readonly ShopDb _db;

    public OrderService(ShopDb db)
    {
        _db = db;
    }

    public Task<object> CreateOrder(
        OrderRequest request,
        CancellationToken cancellationToken)
    {
        return OrderController.CreateOrder(request, _db, cancellationToken);
    }
}