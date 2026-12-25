using System.IO;
using System.Net.Sockets;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Sends a request whose method token reaches the server exactly as given.</summary>
internal static class ScimRawExchange
{
    /// <summary>Sends a request without a body and returns the status and the JSON body of the answer.</summary>
    /// <remarks>
    ///     WHY: <see cref="HttpClient" /> sends the known methods in upper case whatever the caller wrote, so only a
    ///     connection of its own can carry another spelling.
    /// </remarks>
    internal static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        Uri address,
        string method,
        string path,
        string? bearer,
        CancellationToken cancellationToken,
        string additionalHeaders = ""
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(address.Host, address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var authorization = bearer is null
            ? string.Empty
            : $"Authorization: Bearer {bearer}\r\n";

        var message = $"{method} {path} HTTP/1.0\r\nHost: localhost\r\n" + authorization + additionalHeaders + "\r\n";

        await stream.WriteAsync(Encoding.ASCII.GetBytes(message), cancellationToken);
        var statusLine = await reader.ReadLineAsync(cancellationToken) ?? string.Empty;
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 }) { }

        var body = await reader.ReadToEndAsync(cancellationToken);

        return ((HttpStatusCode)int.Parse(
            statusLine
                .Split(' ')[1],
            CultureInfo.InvariantCulture), body.Length == 0
            ? default
            : JsonDocument
                .Parse(body)
                .RootElement
                .Clone());
    }
}
