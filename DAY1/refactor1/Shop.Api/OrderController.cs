using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LegacyShop.Api;

public class Customer
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; }
    public bool IsBlocked { get; set; }
    public string Tier { get; set; } = "STANDARD";
    public int LoyaltyPoints { get; set; }
    public decimal CreditLimit { get; set; }
    public decimal OutstandingBalance { get; set; }
}

public class Product
{
    public int Id { get; set; }
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public decimal? SalePrice { get; set; }
    public DateTime? SaleEndsUtc { get; set; }
    public int Stock { get; set; }
    public int Reserved { get; set; }
    public int MaxPerOrder { get; set; }
    public decimal WeightKg { get; set; }
    public bool IsActive { get; set; }
}

public class Coupon
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public decimal Percent { get; set; }
    public decimal FlatAmount { get; set; }
    public decimal MinSubtotal { get; set; }
    public DateTime? ExpiresUtc { get; set; }
    public int MaxUses { get; set; }
    public int Uses { get; set; }
    public bool IsActive { get; set; }
}

public class Order
{
    public int Id { get; set; }
    public string OrderNumber { get; set; } = "";
    public int CustomerId { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Shipping { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = "NEW";
    public DateTime CreatedUtc { get; set; }
    public DateTime? DeliveryDate { get; set; }
    public string ShipLine1 { get; set; } = "";
    public string ShipCity { get; set; } = "";
    public string ShipPostal { get; set; } = "";
    public string ShipCountry { get; set; } = "";
    public string? CouponCode { get; set; }
    public string? Notes { get; set; }
    public List<OrderItem> Items { get; set; } = new();
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public string Sku { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public class AuditLog
{
    public int Id { get; set; }
    public string Entity { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

public class ShopDb : DbContext
{
    public ShopDb(DbContextOptions<ShopDb> options) : base(options) { }

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
}

public class AddressRequest
{
    public string? Line1 { get; set; }
    public string? City { get; set; }
    public string? Postal { get; set; }
    public string? Country { get; set; }
}

public class OrderItemRequest
{
    public string? Sku { get; set; }
    public int Quantity { get; set; }
}

public class OrderRequest
{
    public int CustomerId { get; set; }
    public string? Email { get; set; }
    public List<OrderItemRequest>? Items { get; set; }
    public AddressRequest? Address { get; set; }
    public bool UseCoupon { get; set; }
    public string? CouponCode { get; set; }
    public string? DeliveryDate { get; set; }
    public string? ShippingMethod { get; set; }
    public string? Notes { get; set; }
}

public static class OrderController
{
    const int MaxLines = 25;
    const int MaxQtyPerLine = 100;
    const decimal FreeShippingThreshold = 100m;
    const decimal DomesticTaxRate = 0.08m;

    public static async Task<object> CreateOrder(
        OrderRequest req,
        ShopDb db,
        System.Threading.CancellationToken cancellationToken = default)
    {
        if (req == null)
            return Results.BadRequest(new { error = "Request body required" });

        if (req.CustomerId <= 0)
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                detail: "Invalid customer id");

        if (req.Items == null || req.Items.Count == 0)
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                detail: "Order has no items",
                extensions: new Dictionary<string, object?> { ["code"] = 1001 });

        if (req.Items.Count >= MaxLines)
            return Results.BadRequest(new { message = "Too many order lines", code = 1002, max = MaxLines });

        var errors = new List<string>();
        var wanted = new Dictionary<string, int>();
        foreach (var it in req.Items)
        {
            if (it == null || string.IsNullOrWhiteSpace(it.Sku))
            {
                errors.Add("Item missing sku");
                continue;
            }
            if (it.Quantity <= 0)
            {
                errors.Add("Bad quantity for " + it.Sku);
                continue;
            }
            if (it.Quantity > MaxQtyPerLine)
            {
                errors.Add("Quantity too large for " + it.Sku);
                continue;
            }
            var key = it.Sku.Trim().ToUpper();
            if (wanted.ContainsKey(key)) wanted[key] += it.Quantity;
            else wanted[key] = it.Quantity;
        }

        if (req.Address == null)
            errors.Add("Address is required");
        else
        {
            if (string.IsNullOrWhiteSpace(req.Address.Line1)) errors.Add("Address line1 is required");
            if (string.IsNullOrWhiteSpace(req.Address.City)) errors.Add("City is required");
            if (string.IsNullOrWhiteSpace(req.Address.Postal)) errors.Add("Postal code is required");
            if (string.IsNullOrWhiteSpace(req.Address.Country) || req.Address.Country.Trim().Length != 2)
                errors.Add("Country must be a 2 letter code");
        }

        if (errors.Count > 0)
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                detail: "Order validation failed",
                extensions: new Dictionary<string, object?> { ["errors"] = errors });

        var customer = await db.Customers.FirstOrDefaultAsync(
    c => c.Id == req.CustomerId, cancellationToken);
        if (customer == null)
            return Results.NotFound(new { error = "Customer not found", customerId = req.CustomerId });

        if (!customer.IsActive)
            return Results.Json(new { success = false, reason = "inactive" }, statusCode: 403);

        if (customer.IsBlocked)
            return Results.Json(new { success = false, reason = "blocked", contact = "support@legacyshop.example" }, statusCode: 403);

        if (!string.IsNullOrEmpty(req.Email) && !string.Equals(req.Email.Trim(), customer.Email, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "Email does not match customer", code = 1010 });

        var skus = wanted.Keys.ToList();
        var products = await db.Products
    .Where(p => skus.Contains(p.Sku) && p.IsActive)
    .ToListAsync(cancellationToken);
        if (products.Count != skus.Count)
        {
            var found = products.Select(p => p.Sku.ToUpper()).ToList();
            var missing = skus.Where(s => !found.Contains(s)).ToList();
            return Results.NotFound(new { message = "Unknown products", missing });
        }

        var now = DateTime.UtcNow;
        decimal subtotal = 0m;
        decimal weight = 0m;
        var itemRows = new List<OrderItem>();

        foreach (var p in products)
        {
            var qty = wanted[p.Sku.ToUpper()];
            var available = p.Stock - p.Reserved;
            if (qty > available)
                return Results.Conflict(new { error = "Insufficient stock", sku = p.Sku, requested = qty, available });

            if (p.MaxPerOrder > 0 && qty > p.MaxPerOrder)
                return Results.BadRequest(new { message = "Max per order exceeded for " + p.Sku, code = 1020 });

            var unit = p.Price;
            if (p.SalePrice.HasValue && (p.SaleEndsUtc == null || p.SaleEndsUtc.Value > now))
                unit = p.SalePrice.Value;

            if (qty >= 50) unit = Math.Round(unit * 0.90m, 2);
            else if (qty >= 10) unit = Math.Round(unit * 0.95m, 2);

            var line = Math.Round(unit * qty, 2);
            subtotal += line;
            weight += p.WeightKg * qty;

            itemRows.Add(new OrderItem
            {
                ProductId = p.Id,
                Sku = p.Sku,
                Quantity = qty,
                UnitPrice = unit,
                LineTotal = line
            });
        }

        DateTime? deliveryDate = null;
        if (!string.IsNullOrEmpty(req.DeliveryDate))
        {
            if (!DateTime.TryParse(
                req.DeliveryDate,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedDate))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    detail: "Invalid delivery date");
            }

            if (parsedDate.Date < now.Date)
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    detail: "Delivery date is in the past");
            }

            deliveryDate = parsedDate;
        }

        bool duplicate = false;
        try
        {
            var cutoff = now.AddMinutes(-2);
            duplicate = db.Orders.Any(o => o.CustomerId == customer.Id && o.CreatedUtc > cutoff && o.Subtotal == subtotal);
        }
        catch { }

        if (duplicate)
            return Results.Conflict(new { error = "Duplicate order detected" });

        decimal discount = 0m;
        string? appliedCoupon = null;
        Coupon? coupon = null;

        if (customer.Tier == "GOLD") discount += Math.Round(subtotal * 0.10m, 2);
        else if (customer.Tier == "SILVER") discount += Math.Round(subtotal * 0.05m, 2);

        if (req.UseCoupon)
        {
            if (string.IsNullOrWhiteSpace(req.CouponCode))
            {
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    detail: "Coupon code is required");
            }

            var code = req.CouponCode.Trim().ToUpper();
            coupon = db.Coupons.FirstOrDefault(c => c.Code == code && c.IsActive);
            if (coupon == null)
                return Results.BadRequest(new { error = "Invalid coupon", code });

            if (coupon.ExpiresUtc.HasValue && coupon.ExpiresUtc.Value < now)
                return Results.BadRequest(new { error = "Coupon expired", expired = coupon.ExpiresUtc });

            if (coupon.MaxUses > 0 && coupon.Uses >= coupon.MaxUses)
                return Results.BadRequest(new { message = "Coupon exhausted", code = 1030 });

            if (subtotal < coupon.MinSubtotal)
                return Results.BadRequest(new { message = "Subtotal too low for coupon", minimum = coupon.MinSubtotal });

            if (coupon.Percent > 0) discount += Math.Round((subtotal - discount) * (coupon.Percent / 100m), 2);
            if (coupon.FlatAmount > 0) discount += coupon.FlatAmount;
            appliedCoupon = coupon.Code;
        }

        var maxDiscount = Math.Round(subtotal * 0.5m, 2);
        if (discount > maxDiscount) discount = maxDiscount;
        if (discount < 0) discount = 0;

        var country = req.Address!.Country!.Trim().ToUpper();
        var method = string.IsNullOrWhiteSpace(req.ShippingMethod) ? "STANDARD" : req.ShippingMethod.Trim().ToUpper();
        if (method != "STANDARD" && method != "EXPRESS")
            return Results.BadRequest(new { error = "Unknown shipping method", method });

        decimal shipping;
        if (country == "US")
        {
            shipping = 5.99m;
            if (weight > 2m) shipping += Math.Round((weight - 2m) * 1.25m, 2);
        }
        else
        {
            shipping = 19.99m;
            if (weight > 1m) shipping += Math.Round((weight - 1m) * 4m, 2);
        }

        if (method == "EXPRESS") shipping += 12m;
        else if (country == "US" && subtotal - discount >= FreeShippingThreshold) shipping = 0m;

        decimal tax = 0m;
        if (country == "US") tax = Math.Round((subtotal - discount) * DomesticTaxRate, 2);

        var total = subtotal - discount + shipping + tax;

        if (customer.CreditLimit > 0 && customer.OutstandingBalance + total > customer.CreditLimit)
            return Results.Json(new { status = "credit_exceeded", limit = customer.CreditLimit, owed = customer.OutstandingBalance }, statusCode: 402);

        var order = new Order
        {
            OrderNumber = "ORD-" + now.ToString("yyyyMMdd") + "-" + (db.Orders.Count() + 1000),
            CustomerId = customer.Id,
            Subtotal = subtotal,
            Discount = discount,
            Shipping = shipping,
            Tax = tax,
            Total = total,
            Status = "NEW",
            CreatedUtc = now,
            DeliveryDate = deliveryDate,
            ShipLine1 = req.Address.Line1!.Trim(),
            ShipCity = req.Address.City!.Trim(),
            ShipPostal = req.Address.Postal!.Trim(),
            ShipCountry = country,
            CouponCode = appliedCoupon,
            Notes = req.Notes?.Trim(),
            Items = itemRows
        };

        var tx = db.Database.BeginTransaction();
        try
        {
            db.Orders.Add(order);
            foreach (var p in products)
            {
                p.Stock -= wanted[p.Sku.ToUpper()];
            }
            customer.OutstandingBalance += total;
            customer.LoyaltyPoints += (int)total;
            db.SaveChanges();
            tx.Commit();
        }
        catch (Exception ex)
        {
            tx.Rollback();
            return Results.Json(new { error = "Could not save order", detail = ex.Message }, statusCode: 500);
        }

        if (coupon != null)
        {
            try
            {
                coupon.Uses++;
                db.SaveChanges();
            }
            catch { }
        }

        try
        {
            db.AuditLogs.Add(new AuditLog
            {
                Entity = "Order",
                Message = "Created " + order.OrderNumber + " for customer " + customer.Id,
                CreatedUtc = now
            });
            await db.SaveChangesAsync();
        }
        catch { }

        return Results.Created("/api/orders/" + order.Id, new
        {
            success = true,
            orderId = order.Id,
            orderNumber = order.OrderNumber,
            status = order.Status,
            subtotal,
            discount,
            shipping,
            tax,
            total,
            items = itemRows.Select(i => new { i.Sku, i.Quantity, i.UnitPrice, i.LineTotal }).ToList()
        });
    }
}
