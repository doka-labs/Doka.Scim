using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>One decoded header field and how HPACK carries it.</summary>
/// <param name="AddToTable">Sends the literal with incremental indexing, so later fields can refer to it.</param>
/// <param name="FromTable">
/// Sends one byte that refers to the most recently indexed field instead of the literal.
/// </param>
internal readonly record struct ScimHttp2Field(
    string Name,
    string Value,
    bool AddToTable = false,
    bool FromTable = false
);

/// <summary>The part of a response body that arrived and how the exchange ended.</summary>
internal sealed record ScimHttp2Download(
    string Status,
    byte[] Body,
    string End
);

/// <summary>
///     Sends one cleartext HTTP/2 request with exactly the given fields and optional trailers, encoded without
///     Huffman coding, so a test controls every decoded header byte.
/// </summary>
internal static class ScimHttp2Exchange
{
    private const byte Data = 0x0;
    private const byte Headers = 0x1;
    private const byte ResetStream = 0x3;
    private const byte Settings = 0x4;
    private const byte WindowUpdate = 0x8;
    private const byte GoAway = 0x7;
    private const byte EndStream = 0x1;
    private const byte EndHeaders = 0x4;
    private const byte Ack = 0x1;

    /// <summary>The outcome when the server resets the connection before a closing frame reaches the client.</summary>
    internal const string Reset = "connection reset";

    /// <summary>Returns the response status, or the HTTP/2 error code of a stream or connection reset.</summary>
    internal static async Task<string> SendAsync(
        Uri endpoint,
        IReadOnlyList<ScimHttp2Field> fields,
        string? body,
        IReadOnlyList<ScimHttp2Field>? trailers,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task>? beforeTheTrailers = null,
        bool completeBody = true
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        var output = new MemoryStream();
        output.Write("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8);
        WriteFrame(output, Settings, 0, 0, []);
        var bodyBytes = body is null
            ? []
            : Encoding.UTF8.GetBytes(body);

        var last = bodyBytes.Length == 0 && trailers is null;
        WriteFrame(
            output,
            Headers,
            (byte)(EndHeaders
                | (last
                    ? EndStream
                    : 0)),
            1,
            Block(fields));

        if (bodyBytes.Length > 0)
        {
            WriteFrame(
                output,
                Data,
                trailers is null && completeBody
                    ? EndStream
                    : (byte)0,
                1,
                bodyBytes);
        }

        if (trailers is not null
            && beforeTheTrailers is not null)
        {
            await stream.WriteAsync(output.ToArray(), cancellationToken);
            await beforeTheTrailers(cancellationToken);
            output.SetLength(0);
        }

        if (trailers is not null)
        {
            WriteFrame(output, Headers, EndHeaders | EndStream, 1, Block(trailers));
        }

        await stream.WriteAsync(output.ToArray(), cancellationToken);

        return await ReadOutcomeAsync(stream, acknowledgeSettings: true, cancellationToken);
    }

    private static async Task<string> ReadOutcomeAsync(
        NetworkStream stream,
        bool acknowledgeSettings,
        CancellationToken cancellationToken,
        int streamId = 1
    )
    {
        while (true)
        {
            var header = new byte[9];
            try
            {
                await stream.ReadExactlyAsync(header, cancellationToken);
            }
            catch (IOException error) when (error.InnerException is SocketException
                {
                    SocketErrorCode: SocketError.ConnectionReset,
                })
            {
                return Reset;
            }

            var length = (header[0] << 16) | (header[1] << 8) | header[2];
            var type = header[3];
            var flags = header[4];
            var id = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5)) & int.MaxValue;
            var payload = new byte[length];
            await stream.ReadExactlyAsync(payload, cancellationToken);
            switch (type)
            {
                case Settings when acknowledgeSettings && (flags & Ack) == 0:
                    var ack = new MemoryStream();
                    WriteFrame(ack, Settings, Ack, 0, []);
                    await stream.WriteAsync(ack.ToArray(), cancellationToken);
                    break;
                case Headers when id == streamId:
                    return Status(payload);
                case ResetStream when id == streamId:
                    return "RST_STREAM " + BinaryPrimitives.ReadUInt32BigEndian(payload);
                case GoAway:
                    return "GOAWAY " + BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(4));
            }
        }
    }

    /// <summary>
    ///     Completes one request on stream 1, then sends a second request on stream 3 of the same connection whose
    ///     body stops before its declared end, and returns the status of the first and the outcome of the second.
    /// </summary>
    internal static async Task<(string First, string Second)> CompleteThenStallAsync(
        Uri endpoint,
        IReadOnlyList<ScimHttp2Field> completeFields,
        string completeBody,
        IReadOnlyList<ScimHttp2Field> stalledFields,
        string stalledBody,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task>? afterTheStall = null
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        var output = new MemoryStream();
        output.Write("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8);
        WriteFrame(output, Settings, 0, 0, []);
        WriteFrame(output, Headers, EndHeaders, 1, Block(completeFields));
        WriteFrame(output, Data, EndStream, 1, Encoding.UTF8.GetBytes(completeBody));
        await stream.WriteAsync(output.ToArray(), cancellationToken);
        var first = await ReadOutcomeAsync(stream, acknowledgeSettings: true, cancellationToken);
        output.SetLength(0);
        WriteFrame(output, Headers, EndHeaders, 3, Block(stalledFields));
        WriteFrame(output, Data, 0, 3, Encoding.UTF8.GetBytes(stalledBody));
        await stream.WriteAsync(output.ToArray(), cancellationToken);
        if (afterTheStall is not null)
        {
            await afterTheStall(cancellationToken);
        }

        var second = await ReadOutcomeAsync(stream, acknowledgeSettings: true, cancellationToken, streamId: 3);

        return (first, second);
    }

    /// <summary>
    ///     Sends one request, announces flow-control windows large enough for the whole response, stops reading
    ///     once the response headers arrived until <paramref name="resume" /> completes and then reports how much of
    ///     the response body arrived and how the exchange ended.
    /// </summary>
    internal static async Task<ScimHttp2Download> DownloadAfterAsync(
        Uri endpoint,
        IReadOnlyList<ScimHttp2Field> fields,
        string body,
        Func<CancellationToken, Task> resume,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        tcp.ReceiveBufferSize = 4096;
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        var output = new MemoryStream();
        output.Write("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8);

        // WHY: With the largest stream and connection windows the server never waits for flow control, so only the
        // transport can hold the response back.
        WriteFrame(output, Settings, 0, 0, [0, 4, 0x7F, 0xFF, 0xFF, 0xFF]);
        WriteFrame(output, WindowUpdate, 0, 0, [0x7F, 0xFF, 0x00, 0x00]);
        WriteFrame(output, Headers, EndHeaders, 1, Block(fields));
        WriteFrame(output, Data, EndStream, 1, Encoding.UTF8.GetBytes(body));
        await stream.WriteAsync(output.ToArray(), cancellationToken);
        var status = string.Empty;
        var received = new MemoryStream();
        var header = new byte[9];
        while (true)
        {
            try
            {
                await stream.ReadExactlyAsync(header, cancellationToken);
                var payload = new byte[(header[0] << 16) | (header[1] << 8) | header[2]];
                await stream.ReadExactlyAsync(payload, cancellationToken);
                var id = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5)) & int.MaxValue;
                switch (header[3])
                {
                    case Headers when id == 1:
                        status = Status(payload);

                        // WHY: The headers prove that the response is under way before the client stops reading.
                        await resume(cancellationToken);
                        break;
                    case Data when id == 1:
                        received.Write(payload);
                        if ((header[4] & EndStream) != 0)
                        {
                            return new ScimHttp2Download(status, received.ToArray(), "complete");
                        }

                        break;
                    case GoAway:
                        return new ScimHttp2Download(
                            status,
                            received.ToArray(),
                            "GOAWAY " + BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(4)));
                }
            }
            catch (EndOfStreamException)
            {
                return new ScimHttp2Download(status, received.ToArray(), "closed");
            }
            catch (IOException error) when (error.InnerException is SocketException
                {
                    SocketErrorCode: SocketError.ConnectionReset,
                })
            {
                return new ScimHttp2Download(status, received.ToArray(), Reset);
            }
        }
    }

    /// <summary>
    ///     Sends a header block without END_HEADERS and no continuation, and returns how the server ends the
    ///     connection.
    /// </summary>
    internal static async Task<string> SendIncompleteHeadersAsync(
        Uri endpoint,
        IReadOnlyList<ScimHttp2Field> fields,
        CancellationToken cancellationToken
    )
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        var output = new MemoryStream();
        output.Write("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8);
        WriteFrame(output, Settings, 0, 0, []);
        WriteFrame(output, Headers, 0, 1, Block(fields));
        await stream.WriteAsync(output.ToArray(), cancellationToken);

        // WHY: While a header block awaits its continuation, any other frame is a protocol error, so not even the
        // server's settings are acknowledged.
        return await ReadOutcomeAsync(stream, acknowledgeSettings: false, cancellationToken);
    }

    /// <summary>
    /// The bytes the server counts for these fields: the decoded name plus the decoded value of each.
    /// </summary>
    internal static int DecodedBytes(
        IEnumerable<ScimHttp2Field> fields
    ) => fields.Sum(field => Encoding.ASCII.GetByteCount(field.Name) + Encoding.ASCII.GetByteCount(field.Value));

    /// <summary>The HPACK block as sent, to compare transport bytes with decoded bytes.</summary>
    internal static int TransportBytes(
        IEnumerable<ScimHttp2Field> fields
    ) => Block(fields)
        .Length;

    private static byte[] Block(
        IEnumerable<ScimHttp2Field> fields
    )
    {
        var block = new MemoryStream();
        foreach (var field in fields)
        {
            if (field.FromTable)
            {
                // WHY: Index 62 is the first dynamic table entry, which is the most recently indexed field.
                block.WriteByte(0x80 | 62);
                continue;
            }

            block.WriteByte(
                field.AddToTable
                    ? (byte)0x40
                    : (byte)0);

            WriteString(block, field.Name);
            WriteString(block, field.Value);
        }

        return block.ToArray();
    }

    private static void WriteString(
        MemoryStream block,
        string text
    )
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        WriteInteger(block, bytes.Length, 7);
        block.Write(bytes);
    }

    private static void WriteInteger(
        MemoryStream block,
        int value,
        int prefixBits
    )
    {
        var limit = (1 << prefixBits) - 1;
        if (value < limit)
        {
            block.WriteByte((byte)value);
            return;
        }

        block.WriteByte((byte)limit);
        value -= limit;
        while (value >= 128)
        {
            block.WriteByte((byte)(value % 128 + 128));
            value /= 128;
        }

        block.WriteByte((byte)value);
    }

    private static void WriteFrame(
        MemoryStream output,
        byte type,
        byte flags,
        int stream,
        byte[] payload
    )
    {
        output.WriteByte((byte)(payload.Length >> 16));
        output.WriteByte((byte)(payload.Length >> 8));
        output.WriteByte((byte)payload.Length);
        output.WriteByte(type);
        output.WriteByte(flags);
        Span<byte> id = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(id, stream);
        output.Write(id);
        output.Write(payload);
    }

    // WHY: The server encodes :status first, as an indexed static entry for common codes or as a literal with the
    // indexed name :status and a plain three-digit value otherwise.
    private static string Status(
        byte[] block
    )
    {
        var first = block[0];
        if ((first & 0x80) != 0)
        {
            return (first & 0x7F) switch
            {
                8 => "200",
                9 => "204",
                10 => "206",
                11 => "304",
                12 => "400",
                13 => "404",
                14 => "500",
                var index => throw new InvalidOperationException("Unexpected indexed status " + index + "."),
            };
        }

        if ((block[1] & 0x80) != 0)
        {
            throw new InvalidOperationException("Huffman-coded status.");
        }

        return Encoding.ASCII.GetString(block, 2, block[1]);
    }
}
