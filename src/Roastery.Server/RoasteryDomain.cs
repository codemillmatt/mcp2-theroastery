using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;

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

internal sealed record ChooseSkuRequestState(
    string Stage,
    string CustomerId,
    IReadOnlyList<string> Candidates,
    int Qty);

internal sealed record ConfirmPriceRequestState(
    string Stage,
    string CustomerId,
    string Sku,
    decimal QuotedUnitPrice,
    int Qty);

internal sealed record ChooseSubstituteRequestState(
    string Stage,
    string CustomerId,
    string OriginalSku,
    IReadOnlyList<string> Candidates,
    int Qty);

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

internal sealed class RequestStateProtector
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private readonly byte[] _signingKey;

    public RequestStateProtector(IConfiguration configuration)
    {
        var signingKey = configuration["RequestState:SigningKey"];
        if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
        {
            throw new InvalidOperationException(
                "Set RequestState__SigningKey to at least 32 characters.");
        }

        _signingKey = Encoding.UTF8.GetBytes(signingKey);
    }

    public string Protect<T>(T state)
        where T : class
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        var signature = HMACSHA256.HashData(_signingKey, payload);
        return JsonSerializer.Serialize(
            new SignedRequestState<T>(state, Base64UrlEncode(signature)),
            JsonOptions);
    }

    public JsonElement Unprotect(string signedState)
    {
        SignedRequestState<JsonElement>? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<SignedRequestState<JsonElement>>(
                signedState,
                JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new McpException("requestState is not valid JSON.", exception);
        }

        if (envelope is null
            || envelope.State.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || string.IsNullOrWhiteSpace(envelope.Signature))
        {
            throw new McpException("requestState is missing its state or signature.");
        }

        byte[] providedSignature;
        try
        {
            providedSignature = Base64UrlDecode(envelope.Signature);
        }
        catch (FormatException exception)
        {
            throw new McpException("requestState has an invalid signature encoding.", exception);
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(envelope.State, JsonOptions);
        var expectedSignature = HMACSHA256.HashData(_signingKey, payload);
        if (!CryptographicOperations.FixedTimeEquals(expectedSignature, providedSignature))
        {
            throw new McpException("requestState signature validation failed.");
        }

        return envelope.State;
    }

    public T Deserialize<T>(JsonElement state)
        where T : class =>
        state.Deserialize<T>(JsonOptions)
        ?? throw new McpException($"requestState is not a valid {typeof(T).Name}.");

    private static string Base64UrlEncode(ReadOnlySpan<byte> value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value
            .Replace('-', '+')
            .Replace('_', '/')
            .PadRight(value.Length + ((4 - value.Length % 4) % 4), '=');
        return Convert.FromBase64String(padded);
    }

    private sealed record SignedRequestState<T>(T State, string Signature);
}

internal static class RoasteryFormatting
{
    public static string Money(decimal amount) =>
        amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"));
}
