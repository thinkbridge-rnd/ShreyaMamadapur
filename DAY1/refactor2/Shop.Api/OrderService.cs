namespace LegacyShop.Api;

public sealed class OrderService
{
    private readonly ShopDb _db;
    private readonly IShippingStrategyResolver _shippingStrategies;

    public OrderService(ShopDb db, IShippingStrategyResolver shippingStrategies)
    {
        _db = db;
        _shippingStrategies = shippingStrategies;
    }

    public Task<object> CreateOrder(
        OrderRequest request,
        CancellationToken cancellationToken)
    {
        return OrderController.CreateOrder(request, _db, _shippingStrategies, cancellationToken);
    }
}