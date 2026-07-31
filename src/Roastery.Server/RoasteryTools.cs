using System.ComponentModel;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Roastery.Server;

[McpServerToolType]
internal sealed class RoasteryTools(
    CatalogService catalog,
    OrderHistoryService history,
    RequestStateProtector requestStateProtector,
    InstanceInfo instance)
{
    [McpServerTool(
        Name = "browse_catalog",
        Title = "Browse the coffee catalog",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Lists every coffee currently sold by The Roastery, including price and stock status.")]
    public string BrowseCatalog()
    {
        var result = new StringBuilder()
            .AppendLine($"Served by instance: {instance.Id}")
            .AppendLine("Catalog:");

        foreach (var product in catalog.Products)
        {
            result.Append("- ")
                .Append(product.Sku)
                .Append(" | ")
                .Append(product.Name)
                .Append(" | ")
                .Append(RoasteryFormatting.Money(product.Price))
                .Append(" | ")
                .AppendLine(product.InStock ? "in stock" : "out of stock");
        }

        return result.ToString().TrimEnd();
    }

    [McpServerTool(
        Name = "reorder",
        Title = "Reorder coffee",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false)]
    [Description("Reorders a coffee from the seeded customer's purchase history.")]
    public string Reorder(
        McpServer server,
        RequestContext<CallToolRequestParams> context,
        [Description("What the customer wants, in their own words.")] string what,
        [Description("Number of bags to order.")] int quantity = 1,
        [Description("Exact SKU for clients that cannot complete MRTR.")] string? sku = null,
        [Description("Accept a discovered price change for clients that cannot complete MRTR.")]
            bool? acceptPriceChange = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        ArgumentOutOfRangeException.ThrowIfLessThan(quantity, 1);

        if (!string.IsNullOrWhiteSpace(context.Params.RequestState))
        {
            throw new McpException("This requestState stage is not implemented yet.");
        }

        var customerId = OrderHistoryService.SeedCustomerId;
        var candidates = history.GetForCustomer(customerId)
            .Select(purchase => purchase.Sku)
            .Distinct(StringComparer.Ordinal)
            .Select(skuValue => (
                Product: catalog.FindBySku(skuValue)
                    ?? throw new InvalidOperationException($"Seed SKU '{skuValue}' is missing."),
                Purchase: history.FindLastPurchase(customerId, skuValue)
                    ?? throw new InvalidOperationException($"Seed history for '{skuValue}' is missing.")))
            .ToList();

        if (candidates.Count == 1)
        {
            return $"Served by instance: {instance.Id}\nOnly one previous purchase matched: {candidates[0].Product.Sku}.";
        }

        var requestState = requestStateProtector.Protect(
            new ChooseSkuRequestState(
                "choose-sku",
                customerId,
                candidates.Select(candidate => candidate.Product.Sku).ToArray(),
                quantity));

        var skuSchema = new ElicitRequestParams.TitledSingleSelectEnumSchema
        {
            Title = "Which coffee should I reorder?",
            Description = "Choose one of the customer's previous purchases.",
            OneOf = candidates
                .Select(candidate => new ElicitRequestParams.EnumSchemaOption
                {
                    Const = candidate.Product.Sku,
                    Title = FormatSkuChoice(candidate.Product, candidate.Purchase),
                })
                .ToList(),
        };

        var elicitation = new ElicitRequestParams
        {
            Message = $"[{instance.Id}] I found three coffees in the customer's order history.",
            RequestedSchema = new ElicitRequestParams.RequestSchema
            {
                Properties = new Dictionary<
                    string,
                    ElicitRequestParams.PrimitiveSchemaDefinition>
                {
                    ["sku"] = skuSchema,
                },
                Required = ["sku"],
            },
        };

        throw new InputRequiredException(
            new Dictionary<string, InputRequest>
            {
                ["skuChoice"] = InputRequest.ForElicitation(elicitation),
            },
            requestState);
    }

    private static string FormatSkuChoice(
        CatalogProduct product,
        PreviousPurchase purchase) =>
        product.Sku switch
        {
            "ETH-YIRG-12" =>
                $"Ethiopia Yirgacheffe 12oz — {RoasteryFormatting.Money(product.Price)} " +
                $"(you paid {RoasteryFormatting.Money(purchase.PricePaid)} in March)",
            "ETH-YIRG-2LB" =>
                $"Ethiopia Yirgacheffe 2lb — {RoasteryFormatting.Money(product.Price)} " +
                $"(you paid {RoasteryFormatting.Money(purchase.PricePaid)} in May)",
            "SUM-MANDH-12" => "Sumatra Mandheling 12oz — out of stock",
            _ => $"{product.Name} — {RoasteryFormatting.Money(product.Price)}",
        };
}
