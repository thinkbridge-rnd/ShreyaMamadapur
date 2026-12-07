using LegacyShop.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

public class OrderValidationTests
{
    private static readonly IShippingStrategyResolver ShippingStrategies = new ShippingStrategyResolver(
        [new StandardShippingStrategy(), new ExpressShippingStrategy()]);

    [Fact]
    public async Task OrderWithNoItemsReturnsBadRequest()
    {
        var request = new OrderRequest
        {
            CustomerId = 1,
            Items = []
        };

        await AssertBadRequest(request);
    }

    [Fact]
    public async Task OrderWithZeroQuantityReturnsBadRequest()
    {
        var request = new OrderRequest
        {
            CustomerId = 1,
            Items = [new OrderItemRequest { Sku = "ABC", Quantity = 0 }],
            Address = new AddressRequest
            {
                Line1 = "123 Main Street",
                City = "Seattle",
                Postal = "98101",
                Country = "US"
            }
        };

        await AssertBadRequest(request);
    }

    [Fact]
    public async Task OrderWithNoAddressReturnsBadRequest()
    {
        var request = new OrderRequest
        {
            CustomerId = 1,
            Items = [new OrderItemRequest { Sku = "ABC", Quantity = 1 }]
        };

        await AssertBadRequest(request);
    }

    private static async Task AssertBadRequest(OrderRequest request)
    {
        var result = await OrderController.CreateOrder(request, db: null!, shippingStrategies: ShippingStrategies);

        var status = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, status.StatusCode);

        var body = Assert.IsAssignableFrom<IValueHttpResult>(result);
        Assert.IsAssignableFrom<ProblemDetails>(body.Value);
    }

    // Test: validation rejects orders with negative quantity
    [Fact]
    public async Task OrderWithNegativeQuantityReturnsBadRequest()
    {
        var request = new OrderRequest
        {
            CustomerId = 1,
            Items = [new OrderItemRequest { Sku = "ABC", Quantity = -1 }],
            Address = new AddressRequest
            {
                Line1 = "123 Main Street",
                City = "Seattle",
                Postal = "98101",
                Country = "US"
            }
        };

        await AssertBadRequest(request);
    }

    // Test: validation rejects an order line with quantity 101
    [Fact]
    public async Task OrderWithQuantity101ReturnsBadRequest()
    {
        var request = new OrderRequest
        {
            CustomerId = 1,
            Items = [new OrderItemRequest { Sku = "ABC", Quantity = 101 }],
            Address = new AddressRequest
            {
                Line1 = "123 Main Street",
                City = "Seattle",
                Postal = "98101",
                Country = "US"
            }
        };

        await AssertBadRequest(request);
    }

    // Test: validation rejects an order item with a blank SKU
    [Fact]
    public async Task OrderWithBlankSkuReturnsBadRequest()
    {
        var request = new OrderRequest
        {
            CustomerId = 1,
            Items = [new OrderItemRequest { Sku = "", Quantity = 1 }],
            Address = new AddressRequest
            {
                Line1 = "123 Main Street",
                City = "Seattle",
                Postal = "98101",
                Country = "US"
            }
        };

        await AssertBadRequest(request);
    }
}