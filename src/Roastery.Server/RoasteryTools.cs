using System.ComponentModel;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Roastery.Server;

[McpServerToolType]
internal sealed class RoasteryTools(
    CatalogService catalog,
    OrderHistoryService history,
    OrderService orders,
    RequestStateProtector requestStateProtector,
    InstanceInfo instance,
    ILogger<RoasteryTools> logger)
{
    private const decimal PriceChangeThreshold = 0.05m;
    private const string SubstituteSku = "COL-HUILA-12";
    private const string CancelSubstitution = "cancel";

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

        if (string.IsNullOrWhiteSpace(context.Params.RequestState))
        {
            return BeginReorder(
                server,
                quantity,
                sku,
                acceptPriceChange);
        }

        var state = requestStateProtector.Unprotect(context.Params.RequestState);
        var stage = ReadRequiredString(state, "stage");
        return stage switch
        {
            "choose-sku" => ContinueAfterSkuChoice(server, context, state),
            "confirm-price" => ContinueAfterPriceConfirmation(context, state),
            "choose-substitute" => ContinueAfterSubstitution(context, state),
            _ => throw new McpException($"Unknown requestState stage '{stage}'."),
        };
    }

    private string BeginReorder(
        McpServer server,
        int quantity,
        string? requestedSku,
        bool? acceptPriceChange)
    {
        logger.LogInformation(
            "Client {ClientName} negotiated MCP {ProtocolVersion}; MRTR supported: {MrtrSupported}",
            server.ClientInfo?.Name ?? "unknown",
            server.NegotiatedProtocolVersion ?? "unknown",
            server.IsMrtrSupported);

        var customerId = OrderHistoryService.SeedCustomerId;
        if (!string.IsNullOrWhiteSpace(requestedSku))
        {
            return ReorderExactSku(
                customerId,
                requestedSku,
                quantity,
                acceptPriceChange);
        }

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

        if (!server.IsMrtrSupported)
        {
            var guidance = new StringBuilder()
                .AppendLine(
                    $"Served by instance: {instance.Id}")
                .AppendLine(
                    $"This stateless client negotiated MCP " +
                    $"{server.NegotiatedProtocolVersion ?? "unknown"} and cannot complete MRTR.")
                .AppendLine("I found these matching SKUs:");
            foreach (var candidate in candidates)
            {
                guidance.Append("- ")
                    .Append(candidate.Product.Sku)
                    .Append(": ")
                    .AppendLine(FormatSkuChoice(candidate.Product, candidate.Purchase));
            }

            return guidance
                .AppendLine("Resend reorder with the chosen sku.")
                .Append(
                    "If the response reports a price change, resend again with " +
                    "acceptPriceChange=true to place the order.")
                .ToString();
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

    private string ReorderExactSku(
        string customerId,
        string requestedSku,
        int quantity,
        bool? acceptPriceChange)
    {
        var product = catalog.FindBySku(requestedSku)
            ?? throw new McpException($"Catalog SKU '{requestedSku}' does not exist.");
        var previousPurchase = history.FindLastPurchase(customerId, product.Sku);
        if (previousPurchase is null && product.Sku != SubstituteSku)
        {
            throw new McpException(
                $"SKU '{requestedSku}' is neither a previous purchase nor the offered substitute.");
        }

        if (!product.InStock)
        {
            var substitute = catalog.FindBySku(SubstituteSku)
                ?? throw new InvalidOperationException($"Seed SKU '{SubstituteSku}' is missing.");
            return
                $"{product.Name} ({product.Sku}) is out of stock.\n" +
                $"Resend with sku=\"{substitute.Sku}\" to order " +
                $"{substitute.Name} at {RoasteryFormatting.Money(substitute.Price)}, " +
                "or do not resend to cancel.\n" +
                $"Served by instance: {instance.Id}";
        }

        if (previousPurchase is not null)
        {
            var priceDelta = Math.Abs(product.Price - previousPurchase.PricePaid)
                / previousPurchase.PricePaid;
            if (priceDelta > PriceChangeThreshold)
            {
                if (acceptPriceChange is null)
                {
                    return
                        $"{product.Sku} now costs {RoasteryFormatting.Money(product.Price)}; " +
                        $"the customer previously paid " +
                        $"{RoasteryFormatting.Money(previousPurchase.PricePaid)}.\n" +
                        "Resend with the same sku and acceptPriceChange=true to place the order, " +
                        "or acceptPriceChange=false to decline.\n" +
                        $"Served by instance: {instance.Id}";
                }

                if (acceptPriceChange is false)
                {
                    return Stopped("the customer declined the new price");
                }
            }
        }

        return PlaceOrder(customerId, product, quantity, product.Price);
    }

    private string ContinueAfterSkuChoice(
        McpServer server,
        RequestContext<CallToolRequestParams> context,
        JsonElement stateElement)
    {
        var state = requestStateProtector.Deserialize<ChooseSkuRequestState>(stateElement);
        ValidateChooseSkuState(state);

        var response = GetElicitResult(context, "skuChoice");
        if (!response.IsAccepted)
        {
            return Stopped($"the SKU choice was {response.Action}");
        }

        var selectedSku = ReadResponseString(response, "sku");
        if (!state.Candidates.Contains(selectedSku, StringComparer.Ordinal))
        {
            throw new McpException("The selected SKU was not offered by the server.");
        }

        var product = catalog.FindBySku(selectedSku)
            ?? throw new McpException($"Catalog SKU '{selectedSku}' no longer exists.");
        var previousPurchase = history.FindLastPurchase(state.CustomerId, selectedSku)
            ?? throw new McpException($"No purchase history exists for SKU '{selectedSku}'.");

        if (!product.InStock)
        {
            RequestSubstitute(state, product);
        }

        var priceDelta = Math.Abs(product.Price - previousPurchase.PricePaid)
            / previousPurchase.PricePaid;
        if (priceDelta > PriceChangeThreshold)
        {
            RequestPriceConfirmation(state, product, previousPurchase);
        }

        return PlaceOrder(state.CustomerId, product, state.Qty, product.Price);
    }

    private string ContinueAfterPriceConfirmation(
        RequestContext<CallToolRequestParams> context,
        JsonElement stateElement)
    {
        var state = requestStateProtector.Deserialize<ConfirmPriceRequestState>(stateElement);
        ValidateConfirmPriceState(state);

        var response = GetElicitResult(context, "priceConfirm");
        if (!response.IsAccepted)
        {
            return Stopped($"the price decision was {response.Action}");
        }

        if (!ReadResponseBoolean(response, "accept"))
        {
            return Stopped("the customer declined the new price");
        }

        var product = catalog.FindBySku(state.Sku)
            ?? throw new McpException($"Catalog SKU '{state.Sku}' no longer exists.");
        if (!product.InStock)
        {
            throw new McpException($"SKU '{state.Sku}' is no longer in stock.");
        }
        if (product.Price != state.QuotedUnitPrice)
        {
            throw new McpException(
                $"SKU '{state.Sku}' changed price after it was quoted; start the reorder again.");
        }

        return PlaceOrder(
            state.CustomerId,
            product,
            state.Qty,
            state.QuotedUnitPrice);
    }

    private string ContinueAfterSubstitution(
        RequestContext<CallToolRequestParams> context,
        JsonElement stateElement)
    {
        var state = requestStateProtector.Deserialize<ChooseSubstituteRequestState>(stateElement);
        ValidateSubstituteState(state);

        var response = GetElicitResult(context, "substitute");
        if (!response.IsAccepted)
        {
            return Stopped($"the substitution choice was {response.Action}");
        }

        var selection = ReadResponseString(response, "selection");
        if (selection == CancelSubstitution)
        {
            return Stopped("the customer chose not to substitute another coffee");
        }
        if (!state.Candidates.Contains(selection, StringComparer.Ordinal))
        {
            throw new McpException("The selected substitute was not offered by the server.");
        }

        var product = catalog.FindBySku(selection)
            ?? throw new McpException($"Substitute SKU '{selection}' no longer exists.");
        if (!product.InStock)
        {
            throw new McpException($"Substitute SKU '{selection}' is no longer in stock.");
        }

        return PlaceOrder(state.CustomerId, product, state.Qty, product.Price);
    }

    private void RequestPriceConfirmation(
        ChooseSkuRequestState state,
        CatalogProduct product,
        PreviousPurchase previousPurchase)
    {
        var title =
            $"Order at the new price of {RoasteryFormatting.Money(product.Price)}? " +
            $"(up from {RoasteryFormatting.Money(previousPurchase.PricePaid)})";
        var elicitation = new ElicitRequestParams
        {
            Message = $"[{instance.Id}] The price changed after I looked up SKU {product.Sku}.",
            RequestedSchema = new ElicitRequestParams.RequestSchema
            {
                Properties = new Dictionary<
                    string,
                    ElicitRequestParams.PrimitiveSchemaDefinition>
                {
                    ["accept"] = new ElicitRequestParams.BooleanSchema
                    {
                        Title = title,
                        Description = "Choose whether to order at the current catalog price.",
                    },
                },
                Required = ["accept"],
            },
        };
        var requestState = requestStateProtector.Protect(
            new ConfirmPriceRequestState(
                "confirm-price",
                state.CustomerId,
                product.Sku,
                product.Price,
                state.Qty));

        throw new InputRequiredException(
            new Dictionary<string, InputRequest>
            {
                ["priceConfirm"] = InputRequest.ForElicitation(elicitation),
            },
            requestState);
    }

    private void RequestSubstitute(
        ChooseSkuRequestState state,
        CatalogProduct unavailableProduct)
    {
        var substitute = catalog.FindBySku(SubstituteSku)
            ?? throw new InvalidOperationException($"Seed SKU '{SubstituteSku}' is missing.");
        var elicitation = new ElicitRequestParams
        {
            Message =
                $"[{instance.Id}] {unavailableProduct.Name} is out of stock. " +
                "Choose a substitute or cancel.",
            RequestedSchema = new ElicitRequestParams.RequestSchema
            {
                Properties = new Dictionary<
                    string,
                    ElicitRequestParams.PrimitiveSchemaDefinition>
                {
                    ["selection"] = new ElicitRequestParams.TitledSingleSelectEnumSchema
                    {
                        Title = "Substitute another coffee?",
                        Description = "Choose the available substitute or cancel this reorder.",
                        OneOf =
                        [
                            new ElicitRequestParams.EnumSchemaOption
                            {
                                Const = substitute.Sku,
                                Title =
                                    $"Colombia Huila 12oz — " +
                                    RoasteryFormatting.Money(substitute.Price),
                            },
                            new ElicitRequestParams.EnumSchemaOption
                            {
                                Const = CancelSubstitution,
                                Title = "Cancel this reorder",
                            },
                        ],
                    },
                },
                Required = ["selection"],
            },
        };
        var requestState = requestStateProtector.Protect(
            new ChooseSubstituteRequestState(
                "choose-substitute",
                state.CustomerId,
                unavailableProduct.Sku,
                [substitute.Sku, CancelSubstitution],
                state.Qty));

        throw new InputRequiredException(
            new Dictionary<string, InputRequest>
            {
                ["substitute"] = InputRequest.ForElicitation(elicitation),
            },
            requestState);
    }

    private string PlaceOrder(
        string customerId,
        CatalogProduct product,
        int quantity,
        decimal quotedUnitPrice)
    {
        var order = orders.Place(customerId, product, quantity, quotedUnitPrice);
        return
            $"Order {order.Id} placed for {order.Quantity} x {product.Name} ({product.Sku}).\n" +
            $"Line total: {RoasteryFormatting.Money(order.Quantity * order.UnitPrice)}\n" +
            $"Served by instance: {instance.Id}";
    }

    private string Stopped(string reason) =>
        $"Reorder stopped because {reason}.\nServed by instance: {instance.Id}";

    private static ElicitResult GetElicitResult(
        RequestContext<CallToolRequestParams> context,
        string responseKey)
    {
        if (context.Params.InputResponses is null
            || !context.Params.InputResponses.TryGetValue(responseKey, out var inputResponse))
        {
            throw new McpException($"Missing input response '{responseKey}'.");
        }

        return inputResponse.Deserialize(InputResponse.ElicitResultJsonTypeInfo)
            ?? throw new McpException($"Input response '{responseKey}' is invalid.");
    }

    private static string ReadResponseString(ElicitResult response, string propertyName)
    {
        if (response.Content is null
            || !response.Content.TryGetValue(propertyName, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            throw new McpException(
                $"Accepted elicitation response is missing string property '{propertyName}'.");
        }

        return value.GetString()
            ?? throw new McpException($"Response property '{propertyName}' cannot be null.");
    }

    private static bool ReadResponseBoolean(ElicitResult response, string propertyName)
    {
        if (response.Content is null
            || !response.Content.TryGetValue(propertyName, out var value)
            || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new McpException(
                $"Accepted elicitation response is missing boolean property '{propertyName}'.");
        }

        return value.GetBoolean();
    }

    private static string ReadRequiredString(JsonElement value, string propertyName)
    {
        if (!value.TryGetProperty(propertyName, out var property)
            || property.ValueKind != JsonValueKind.String)
        {
            throw new McpException($"requestState is missing string property '{propertyName}'.");
        }

        return property.GetString()
            ?? throw new McpException($"requestState property '{propertyName}' cannot be null.");
    }

    private void ValidateChooseSkuState(ChooseSkuRequestState state)
    {
        var expectedCandidates = history.GetForCustomer(OrderHistoryService.SeedCustomerId)
            .Select(purchase => purchase.Sku)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (state.Stage != "choose-sku"
            || state.CustomerId != OrderHistoryService.SeedCustomerId
            || state.Qty < 1
            || !state.Candidates.SequenceEqual(expectedCandidates, StringComparer.Ordinal))
        {
            throw new McpException("requestState failed choose-sku validation.");
        }
    }

    private void ValidateConfirmPriceState(ConfirmPriceRequestState state)
    {
        var product = catalog.FindBySku(state.Sku);
        var purchase = history.FindLastPurchase(state.CustomerId, state.Sku);
        if (state.Stage != "confirm-price"
            || state.CustomerId != OrderHistoryService.SeedCustomerId
            || state.Qty < 1
            || product is null
            || purchase is null
            || state.QuotedUnitPrice != product.Price
            || Math.Abs(product.Price - purchase.PricePaid) / purchase.PricePaid
                <= PriceChangeThreshold)
        {
            throw new McpException("requestState failed confirm-price validation.");
        }
    }

    private void ValidateSubstituteState(ChooseSubstituteRequestState state)
    {
        var original = catalog.FindBySku(state.OriginalSku);
        if (state.Stage != "choose-substitute"
            || state.CustomerId != OrderHistoryService.SeedCustomerId
            || state.Qty < 1
            || original is null
            || original.InStock
            || !state.Candidates.SequenceEqual(
                [SubstituteSku, CancelSubstitution],
                StringComparer.Ordinal))
        {
            throw new McpException("requestState failed choose-substitute validation.");
        }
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
