using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Roastery.Server;

[McpServerToolType]
internal sealed class RoasteryTools(
    CatalogService catalog,
    OrderHistoryService history)
{
    private const string ChoiceRequest = "coffeeChoice";
    private const string SkuProperty = "sku";

    [McpServerTool(
        Name = "get_reorder_quote",
        Title = "Get a coffee reorder quote",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description(
        "Gets a current one-bag quote for one of the seeded customer's previous coffee purchases.")]
    public string GetReorderQuote(
        McpServer server,
        RequestContext<CallToolRequestParams> context)
    {
        var purchases = GetPreviousPurchases();

        if (context.Params.InputResponses is not null)
        {
            if (!context.Params.InputResponses.TryGetValue(
                    ChoiceRequest,
                    out var inputResponse))
            {
                throw new McpException($"Missing input response '{ChoiceRequest}'.");
            }

            return CompleteQuote(inputResponse, purchases);
        }

        if (!server.IsMrtrSupported)
        {
            throw new McpException(
                "This tool requires a client that supports MCP multi round-trip requests.");
        }

        if (context.JsonRpcRequest.Context?.ClientCapabilities?.Elicitation?.Form is null)
        {
            throw new McpException(
                "This tool requires a client that supports form elicitation.");
        }

        if (purchases.Count == 0)
        {
            return "No previous coffee purchases were found.";
        }

        if (purchases.Count == 1)
        {
            return FormatQuote(purchases[0].Product, purchases[0].Purchase);
        }

        throw new InputRequiredException(
            inputRequests: new Dictionary<string, InputRequest>
            {
                [ChoiceRequest] = InputRequest.ForElicitation(new ElicitRequestParams
                {
                    Message =
                        "I found more than one coffee in your order history. " +
                        "Choose one for a current quote.",
                    RequestedSchema = new ElicitRequestParams.RequestSchema
                    {
                        Properties = new Dictionary<
                            string,
                            ElicitRequestParams.PrimitiveSchemaDefinition>
                        {
                            [SkuProperty] =
                                new ElicitRequestParams.TitledSingleSelectEnumSchema
                                {
                                    Title = "Which coffee should I quote?",
                                    Description = "Choose one of your previous purchases.",
                                    OneOf = purchases
                                        .Select(choice =>
                                            new ElicitRequestParams.EnumSchemaOption
                                            {
                                                Const = choice.Product.Sku,
                                                Title =
                                                    $"{choice.Product.Name} - last ordered " +
                                                    RoasteryFormatting.Date(
                                                        choice.Purchase.Date),
                                            })
                                        .ToList(),
                                },
                        },
                        Required = [SkuProperty],
                    },
                }),
            });
    }

    private IReadOnlyList<PurchaseChoice> GetPreviousPurchases() =>
        history.GetForCustomer(OrderHistoryService.SeedCustomerId)
            .Select(purchase => new PurchaseChoice(
                catalog.FindBySku(purchase.Sku)
                    ?? throw new InvalidOperationException(
                        $"Seed SKU '{purchase.Sku}' is missing from the catalog."),
                purchase))
            .ToList();

    private static string CompleteQuote(
        InputResponse inputResponse,
        IReadOnlyList<PurchaseChoice> purchases)
    {
        var response = inputResponse.Deserialize(InputResponse.ElicitResultJsonTypeInfo)
            ?? throw new McpException($"Input response '{ChoiceRequest}' is invalid.");

        if (!response.IsAccepted)
        {
            return $"Quote canceled ({response.Action}). No order was placed.";
        }

        if (response.Content is null
            || !response.Content.TryGetValue(SkuProperty, out var skuValue)
            || skuValue.ValueKind != JsonValueKind.String)
        {
            throw new McpException(
                $"Accepted elicitation response is missing '{SkuProperty}'.");
        }

        var selectedSku = skuValue.GetString();
        var selection = purchases.FirstOrDefault(choice =>
            string.Equals(choice.Product.Sku, selectedSku, StringComparison.Ordinal));
        if (selection is null)
        {
            throw new McpException("The selected coffee was not offered by the server.");
        }

        return FormatQuote(selection.Product, selection.Purchase);
    }

    private static string FormatQuote(
        CatalogProduct product,
        PreviousPurchase purchase) =>
        $"Current quote: 1 x {product.Name} ({product.Sku}) for " +
        $"{RoasteryFormatting.Money(product.Price)}. " +
        $"You last paid {RoasteryFormatting.Money(purchase.PricePaid)} on " +
        $"{RoasteryFormatting.Date(purchase.Date)}. No order was placed.";

    private sealed record PurchaseChoice(
        CatalogProduct Product,
        PreviousPurchase Purchase);
}
