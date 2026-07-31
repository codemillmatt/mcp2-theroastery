using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Server;

namespace Roastery.Server;

[McpServerToolType]
internal sealed class RoasteryTools(
    CatalogService catalog,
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
}
