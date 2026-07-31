namespace Roastery.Client;

internal sealed record ClientArguments(Uri Endpoint, bool Verbose)
{
    public static ClientArguments Parse(string[] args)
    {
        var endpointText =
            Environment.GetEnvironmentVariable("ROASTERY_ENDPOINT")
            ?? "http://localhost:5233/mcp";
        var verbose = false;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--verbose":
                    verbose = true;
                    break;
                case "--endpoint" when index + 1 < args.Length:
                    endpointText = args[++index];
                    break;
                case "--endpoint":
                    throw new ArgumentException("--endpoint requires an absolute URI.");
                default:
                    throw new ArgumentException(
                        $"Unknown option '{args[index]}'. Use --verbose or --endpoint <URI>.");
            }
        }

        if (!Uri.TryCreate(endpointText, UriKind.Absolute, out var endpoint)
            || endpoint.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException(
                $"Endpoint '{endpointText}' must be an absolute HTTP or HTTPS URI.");
        }

        return new ClientArguments(endpoint, verbose);
    }
}
