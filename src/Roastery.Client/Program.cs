using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Roastery.Client;

var arguments = ClientArguments.Parse(args);
using var httpClient = new HttpClient(
    new WireLoggingHandler(new SocketsHttpHandler(), arguments.Verbose));
await using var transport = new HttpClientTransport(
    new HttpClientTransportOptions
    {
        Endpoint = arguments.Endpoint,
        Name = "roastery-console",
        TransportMode = HttpTransportMode.StreamableHttp,
    },
    httpClient);

await using var client = await McpClient.CreateAsync(
    transport,
    new McpClientOptions
    {
        ProtocolVersion = "2026-07-28",
        ClientInfo = new Implementation
        {
            Name = "roastery-console",
            Version = "1.0.0",
        },
        Handlers = new McpClientHandlers
        {
            ElicitationHandler = ConsoleElicitationHandler.HandleAsync,
        },
    });

Console.WriteLine("Calling reorder(\"my usual coffee\")...");
var result = await client.CallToolAsync(
    "reorder",
    new Dictionary<string, object?>
    {
        ["what"] = "my usual coffee",
    });

Console.WriteLine();
Console.WriteLine(result.IsError is true ? "Tool error:" : "Final result:");
foreach (var text in result.Content.OfType<TextContentBlock>())
{
    Console.WriteLine(text.Text);
}

Environment.ExitCode = result.IsError is true ? 1 : 0;
