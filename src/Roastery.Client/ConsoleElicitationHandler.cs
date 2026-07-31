using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Roastery.Client;

internal static class ConsoleElicitationHandler
{
    public static async ValueTask<ElicitResult> HandleAsync(
        ElicitRequestParams? request,
        CancellationToken cancellationToken)
    {
        if (request?.RequestedSchema is null)
        {
            throw new McpException("The console client supports form elicitation only.");
        }

        Console.WriteLine();
        Console.WriteLine(request.Message);

        var content = new Dictionary<string, JsonElement>();
        foreach (var (propertyName, schema) in request.RequestedSchema.Properties)
        {
            switch (schema)
            {
                case ElicitRequestParams.TitledSingleSelectEnumSchema singleSelect:
                {
                    Console.WriteLine(singleSelect.Title ?? propertyName);
                    for (var index = 0; index < singleSelect.OneOf.Count; index++)
                    {
                        Console.WriteLine($"{index + 1}. {singleSelect.OneOf[index].Title}");
                    }

                    while (true)
                    {
                        Console.Write("Choose a number or type cancel: ");
                        var input = await ReadLineAsync(cancellationToken);
                        if (IsCancel(input))
                        {
                            return Cancel();
                        }
                        if (int.TryParse(input, out var selection)
                            && selection >= 1
                            && selection <= singleSelect.OneOf.Count)
                        {
                            content[propertyName] = JsonSerializer.SerializeToElement(
                                singleSelect.OneOf[selection - 1].Const);
                            break;
                        }

                        Console.WriteLine(
                            $"Enter a number from 1 to {singleSelect.OneOf.Count}, or cancel.");
                    }
                    break;
                }
                case ElicitRequestParams.BooleanSchema boolean:
                {
                    Console.WriteLine(boolean.Title ?? propertyName);
                    while (true)
                    {
                        Console.Write("Enter y, n, or cancel: ");
                        var input = await ReadLineAsync(cancellationToken);
                        if (IsCancel(input))
                        {
                            return Cancel();
                        }
                        if (input.Equals("y", StringComparison.OrdinalIgnoreCase)
                            || input.Equals("yes", StringComparison.OrdinalIgnoreCase))
                        {
                            content[propertyName] = JsonSerializer.SerializeToElement(true);
                            break;
                        }
                        if (input.Equals("n", StringComparison.OrdinalIgnoreCase)
                            || input.Equals("no", StringComparison.OrdinalIgnoreCase))
                        {
                            content[propertyName] = JsonSerializer.SerializeToElement(false);
                            break;
                        }

                        Console.WriteLine("Enter y, n, or cancel.");
                    }
                    break;
                }
                default:
                    throw new McpException(
                        $"Unsupported elicitation schema '{schema.GetType().Name}'.");
            }
        }

        return new ElicitResult
        {
            Action = "accept",
            Content = content,
        };
    }

    private static async ValueTask<string> ReadLineAsync(
        CancellationToken cancellationToken) =>
        await Console.In.ReadLineAsync(cancellationToken)
        ?? throw new EndOfStreamException("Standard input closed during elicitation.");

    private static bool IsCancel(string input) =>
        input.Equals("cancel", StringComparison.OrdinalIgnoreCase);

    private static ElicitResult Cancel() => new()
    {
        Action = "cancel",
    };
}
