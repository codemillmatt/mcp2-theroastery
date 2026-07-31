using System.Collections.Concurrent;
using System.Globalization;

namespace Roastery.Server;

internal sealed record CatalogProduct(
    string Sku,
    string Name,
    decimal Price,
    bool InStock);

internal sealed record PreviousPurchase(
    DateOnly Date,
    string Sku,
    decimal PricePaid);

internal sealed record PlacedOrder(
    string Id,
    string CustomerId,
    string Sku,
    int Quantity,
    decimal UnitPrice);

internal sealed class CatalogService
{
    private static readonly IReadOnlyList<CatalogProduct> SeedProducts =
    [
        new("ETH-YIRG-12", "Ethiopia Yirgacheffe, 12oz whole bean", 18.50m, true),
        new("ETH-YIRG-2LB", "Ethiopia Yirgacheffe, 2lb whole bean", 52.00m, true),
        new("COL-HUILA-12", "Colombia Huila, 12oz", 16.00m, true),
        new("SUM-MANDH-12", "Sumatra Mandheling, 12oz", 17.25m, false),
        new("DECAF-COL-12", "Colombia Decaf, 12oz", 17.00m, true),
    ];

    public IReadOnlyList<CatalogProduct> Products => SeedProducts;

    public CatalogProduct? FindBySku(string sku) =>
        SeedProducts.FirstOrDefault(product =>
            string.Equals(product.Sku, sku, StringComparison.OrdinalIgnoreCase));
}

internal sealed class OrderHistoryService
{
    public const string SeedCustomerId = "cust_001";

    private static readonly IReadOnlyList<PreviousPurchase> SeedHistory =
    [
        new(new DateOnly(2026, 3, 14), "ETH-YIRG-12", 15.75m),
        new(new DateOnly(2026, 5, 2), "ETH-YIRG-2LB", 47.00m),
        new(new DateOnly(2026, 6, 20), "SUM-MANDH-12", 16.50m),
    ];

    public IReadOnlyList<PreviousPurchase> GetForCustomer(string customerId) =>
        string.Equals(customerId, SeedCustomerId, StringComparison.Ordinal)
            ? SeedHistory
            : [];

    public PreviousPurchase? FindLastPurchase(string customerId, string sku) =>
        GetForCustomer(customerId)
            .Where(purchase => string.Equals(purchase.Sku, sku, StringComparison.OrdinalIgnoreCase))
            .MaxBy(purchase => purchase.Date);
}

internal sealed class OrderService
{
    private readonly ConcurrentDictionary<string, PlacedOrder> _orders = new();
    private int _nextOrderNumber;

    public PlacedOrder Place(
        string customerId,
        CatalogProduct product,
        int quantity,
        decimal quotedUnitPrice)
    {
        var orderId = $"ord_{Interlocked.Increment(ref _nextOrderNumber):D4}";
        var order = new PlacedOrder(orderId, customerId, product.Sku, quantity, quotedUnitPrice);
        _orders[orderId] = order;
        return order;
    }
}

internal sealed class InstanceInfo
{
    public string Id { get; } =
        Environment.GetEnvironmentVariable("ROASTERY_INSTANCE_ID")
        ?? Environment.MachineName;
}

internal static class RoasteryFormatting
{
    public static string Money(decimal amount) =>
        amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"));
}
