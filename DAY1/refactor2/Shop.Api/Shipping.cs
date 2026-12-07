using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace LegacyShop.Api;

public readonly record struct ShippingContext(string Country, decimal WeightKg, decimal NetSubtotal)
{
    public bool IsDomestic => Country == "US";
}

public interface IShippingStrategy
{
    string Method { get; }

    decimal Calculate(ShippingContext context);
}

public interface IShippingStrategyResolver
{
    bool TryResolve(string method, [NotNullWhen(true)] out IShippingStrategy? strategy);
}

public sealed class ShippingStrategyResolver : IShippingStrategyResolver
{
    private readonly Dictionary<string, IShippingStrategy> _strategies;

    public ShippingStrategyResolver(IEnumerable<IShippingStrategy> strategies)
    {
        _strategies = strategies.ToDictionary(s => s.Method, StringComparer.OrdinalIgnoreCase);
    }

    public bool TryResolve(string method, [NotNullWhen(true)] out IShippingStrategy? strategy)
    {
        return _strategies.TryGetValue(method, out strategy);
    }
}

internal static class ShippingRates
{
    public static decimal BaseCharge(ShippingContext context)
    {
        if (context.IsDomestic)
        {
            var domestic = 5.99m;
            if (context.WeightKg > 2m) domestic += Math.Round((context.WeightKg - 2m) * 1.25m, 2);
            return domestic;
        }

        var international = 19.99m;
        if (context.WeightKg > 1m) international += Math.Round((context.WeightKg - 1m) * 4m, 2);
        return international;
    }
}

public sealed class StandardShippingStrategy : IShippingStrategy
{
    private const decimal FreeShippingThreshold = 100m;

    public string Method => "STANDARD";

    public decimal Calculate(ShippingContext context)
    {
        if (context.IsDomestic && context.NetSubtotal >= FreeShippingThreshold) return 0m;
        return ShippingRates.BaseCharge(context);
    }
}

public sealed class ExpressShippingStrategy : IShippingStrategy
{
    public string Method => "EXPRESS";

    public decimal Calculate(ShippingContext context)
    {
        return ShippingRates.BaseCharge(context) + 12m;
    }
}
