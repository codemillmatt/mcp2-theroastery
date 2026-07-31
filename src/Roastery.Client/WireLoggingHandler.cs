using System.Net.Http.Headers;

namespace Roastery.Client;

internal sealed class WireLoggingHandler(
    HttpMessageHandler innerHandler,
    bool verbose)
    : DelegatingHandler(innerHandler)
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (verbose)
        {
            await WriteRequestAsync(request, cancellationToken);
        }

        var response = await base.SendAsync(request, cancellationToken);
        if (verbose)
        {
            await WriteResponseAsync(response, cancellationToken);
        }

        return response;
    }

    private static async Task WriteRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine($"--> {request.Method} {request.RequestUri}");
        WriteHeaders(request.Headers, "-->");

        if (request.Content is not null)
        {
            await request.Content.LoadIntoBufferAsync(cancellationToken);
            WriteHeaders(request.Content.Headers, "-->");
            Console.Error.WriteLine(
                $"--> {await request.Content.ReadAsStringAsync(cancellationToken)}");
        }
    }

    private static async Task WriteResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        Console.Error.WriteLine($"<-- {(int)response.StatusCode} {response.ReasonPhrase}");
        WriteHeaders(response.Headers, "<--");

        if (response.Content is null)
        {
            return;
        }

        var originalContent = response.Content;
        var body = await originalContent.ReadAsByteArrayAsync(cancellationToken);
        WriteHeaders(originalContent.Headers, "<--");
        Console.Error.WriteLine($"<-- {System.Text.Encoding.UTF8.GetString(body)}");

        var replacement = new ByteArrayContent(body);
        CopyHeaders(originalContent.Headers, replacement.Headers);
        response.Content = replacement;
        originalContent.Dispose();
    }

    private static void WriteHeaders(HttpHeaders headers, string prefix)
    {
        foreach (var header in headers)
        {
            Console.Error.WriteLine(
                $"{prefix} {header.Key}: {string.Join(", ", header.Value)}");
        }
    }

    private static void CopyHeaders(HttpHeaders source, HttpHeaders destination)
    {
        foreach (var header in source)
        {
            destination.TryAddWithoutValidation(header.Key, header.Value);
        }
    }
}
