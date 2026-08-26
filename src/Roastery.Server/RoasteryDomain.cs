using System.Globalization;

namespace Roastery.Server;

internal sealed record CatalogProduct(
    string Sku,
    string Name,
    decimal Price);

internal sealed record PreviousPurchase(
    DateOnly Date,
    string Sku,
    decimal PricePaid);

internal sealed class CatalogService
{
    private static readonly IReadOnlyList<CatalogProduct> SeedProducts =
    [
        new("ETH-YIRG-12", "Ethiopia Yirgacheffe, 12oz whole bean", 18.50m),
        new("COL-HUILA-12", "Colombia Huila, 12oz whole bean", 16.00m),
    ];

    public CatalogProduct? FindBySku(string sku) =>
        SeedProducts.FirstOrDefault(product =>
            string.Equals(product.Sku, sku, StringComparison.Ordinal));
}

internal sealed class OrderHistoryService
{
    public const string SeedCustomerId = "cust_001";

    private static readonly IReadOnlyList<PreviousPurchase> SeedHistory =
    [
        new(new DateOnly(2026, 3, 14), "ETH-YIRG-12", 15.75m),
        new(new DateOnly(2026, 5, 2), "COL-HUILA-12", 14.50m),
    ];

    public IReadOnlyList<PreviousPurchase> GetForCustomer(string customerId) =>
        string.Equals(customerId, SeedCustomerId, StringComparison.Ordinal)
            ? SeedHistory
            : [];
}

internal static class RoasteryFormatting
{
    public static string Money(decimal amount) =>
        amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"));

    public static string Date(DateOnly date) =>
        date.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
}
