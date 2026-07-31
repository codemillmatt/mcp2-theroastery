using ModelContextProtocol.Protocol;
using Roastery.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<CatalogService>();
builder.Services.AddSingleton<OrderHistoryService>();
builder.Services.AddSingleton<OrderService>();
builder.Services.AddSingleton<InstanceInfo>();
builder.Services.AddSingleton<RequestStateProtector>();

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
            "Browse the coffee catalog and reorder a customer's previous purchase.";
    })
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<RoasteryTools>();

var app = builder.Build();

app.MapGet("/", (InstanceInfo instance) => Results.Ok(new
{
    service = "The Roastery MCP server",
    instance = instance.Id,
    endpoint = "/mcp",
}));
app.MapMcp("/mcp");

app.Run();
