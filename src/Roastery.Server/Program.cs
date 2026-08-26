using ModelContextProtocol.Protocol;
using Roastery.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<CatalogService>();
builder.Services.AddSingleton<OrderHistoryService>();

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new Implementation
        {
            Name = "roastery",
            Title = "The Roastery",
            Version = "1.0.0",
        };
        options.ServerInstructions =
            "Get a current quote for one of the customer's previous coffee purchases.";
    })
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<RoasteryTools>();

var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    service = "The Roastery MCP server",
    endpoint = "/mcp",
}));
app.MapMcp("/mcp");

app.Run();
