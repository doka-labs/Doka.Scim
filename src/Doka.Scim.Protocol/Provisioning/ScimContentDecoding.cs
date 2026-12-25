namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Decodes a request body from the content codings the transport reported.</summary>
internal static class ScimContentDecoding
{
    private static readonly uint[] s_crc = MakeCrcTable();
    private static ReadOnlySpan<byte> GzipSignature => [0x1f, 0x8b];

    internal static ReadOnlyMemory<byte> Decode(
        ReadOnlyMemory<byte> encoded,
        DecompressionMethods coding,
        int limit,
        [InstantHandle] Action checkDeadline
    )
    {
        using var output = new MemoryStream();
        var chunk = ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            if (coding == DecompressionMethods.Brotli)
            {
                using var decoder = new BrotliDecoder();
                var remaining = encoded.Span;
                while (true)
                {
                    checkDeadline();
                    var status = decoder.Decompress(remaining, chunk, out var consumed, out var written);
                    Append(output, chunk.AsSpan(0, written), limit);
                    remaining = remaining[consumed..];
                    if (status == OperationStatus.Done
                        && remaining.Length == 0)
                    {
                        break;
                    }

                    if (status != OperationStatus.DestinationTooSmall
                        || written == 0)
                    {
                        throw BadCoding();
                    }
                }
            }
            else if (coding == DecompressionMethods.Deflate)
            {
                using var framed = new FramedInput(encoded, 0, false);
                using var decoder = new ZLibStream(framed, CompressionMode.Decompress);
                Drain(decoder, output, chunk, limit, checkDeadline);
                if (!framed.AtBoundary
                    || framed.Offset != encoded.Length)
                {
                    throw BadCoding();
                }
            }
            else if (coding == DecompressionMethods.GZip)
            {
                var next = 0;
                do
                {
                    checkDeadline();
                    var start = ReadHeader(encoded.Span, next);
                    using var framed = new FramedInput(encoded, start, true);
                    using var inflater = new DeflateStream(framed, CompressionMode.Decompress);
                    var initial = checked((int)output.Length);
                    Drain(inflater, output, chunk, limit, checkDeadline);
                    next = framed.Offset;
                    if (!framed.AtBoundary
                        || next > encoded.Length - 8)
                    {
                        throw BadCoding();
                    }

                    var length = checked((int)output.Length - initial);
                    var trailer = encoded.Span[next..];
                    if (BinaryPrimitives.ReadUInt32LittleEndian(trailer[4..]) != length
                        || BinaryPrimitives.ReadUInt32LittleEndian(trailer)
                        != Crc(
                            output
                                .GetBuffer()
                                .AsSpan(initial, length)))
                    {
                        throw BadCoding();
                    }

                    next += 8;
                } while (next < encoded.Length);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(coding));
            }
        }
        catch (InvalidDataException)
        {
            throw BadCoding();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk, true);
        }

        return output
            .GetBuffer()
            .AsMemory(0, checked((int)output.Length));
    }

    private static void Drain(
        Stream decoder,
        MemoryStream target,
        byte[] chunk,
        int limit,
        [InstantHandle] Action checkDeadline
    )
    {
        int read;
        do
        {
            checkDeadline();
            read = decoder.Read(chunk);
            Append(target, chunk.AsSpan(0, read), limit);
        } while (read != 0);
    }

    internal static void Append(
        MemoryStream output,
        ReadOnlySpan<byte> chunk,
        int limit
    )
    {
        if (output.Length + chunk.Length > limit)
        {
            throw TooLarge(limit);
        }

        output.Write(chunk);
    }

    internal static ScimProtocolException TooLarge(
        int limit
    ) => new(
        ScimHttpStatusCodes.ContentTooLarge,
        null,
        FormattableString.Invariant($"The request payload exceeds {limit} bytes."));

    private static ScimProtocolException BadCoding() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidSyntax,
        "The encoded request is invalid or incomplete.");

    private static int ReadHeader(
        ReadOnlySpan<byte> bytes,
        int start
    )
    {
        if (bytes.Length - start < 18
            || !bytes[start..]
                .StartsWith(GzipSignature)
            || bytes[start + 2] != 8
            || (bytes[start + 3] & 0xe0) != 0)
        {
            throw BadCoding();
        }

        int flags = bytes[start + 3];
        var offset = start + 10;
        if ((flags & 4) != 0)
        {
            int extra = BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
            offset += 2;
            if (extra > bytes.Length - offset - 8)
            {
                throw BadCoding();
            }

            offset += extra;
        }

        for (var flag = 8; flag <= 16; flag *= 2)
        {
            if ((flags & flag) != 0)
            {
                var zero = bytes[offset..^8]
                    .IndexOf((byte)0);

                if (zero < 0)
                {
                    throw BadCoding();
                }

                offset += zero + 1;
            }
        }

        if ((flags & 2) != 0)
        {
            if (bytes.Length - offset < 10
                || BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..])
                != (ushort)(Crc(bytes[start..offset]) & 0xffff))
            {
                throw BadCoding();
            }

            offset += 2;
        }

        return offset;
    }

    private static uint Crc(
        ReadOnlySpan<byte> bytes
    )
    {
        var value = uint.MaxValue;
        foreach (var b in bytes)
        {
            value = (value >> 8) ^ s_crc[(value ^ b) & 0xff];
        }

        return ~value;
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) == 0
                    ? value >> 1
                    : (value >> 1) ^ 0xedb88320;
            }

            table[i] = value;
        }

        return table;
    }

    // WHY: DeflateStream can finish before returning all bytes from a buffered read. Deliver the final
    // byte of each possible member separately so the end of the actual member is observable.
    private sealed class FramedInput : Stream
    {
        private readonly ReadOnlyMemory<byte> _bytes;
        private readonly bool _gzip;
        private int _boundary = -1;
        private int _scan;

        public FramedInput(
            ReadOnlyMemory<byte> bytes,
            int start,
            bool gzip
        )
        {
            _bytes = bytes;
            _gzip = gzip;
            _scan = start;
            Offset = start;
        }

        internal int Offset { get; private set; }
        internal bool AtBoundary => Offset == _boundary;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _bytes.Length;
        public override long Position { get => Offset; set => throw new NotSupportedException(); }

        public override int Read(
            byte[] buffer,
            int offset,
            int count
        ) => Read(buffer.AsSpan(offset, count));

        public override int Read(
            Span<byte> buffer
        )
        {
            if (buffer.IsEmpty)
            {
                return 0;
            }

            if (Offset >= _boundary)
            {
                _boundary = _gzip
                    ? NextMemberBoundary()
                    : _bytes.Length;
            }

            if (Offset >= _boundary)
            {
                throw BadCoding();
            }

            var count = Math.Min(buffer.Length, Math.Max(1, _boundary - Offset - 1));
            _bytes
                .Span
                .Slice(Offset, count)
                .CopyTo(buffer);

            Offset += count;

            return count;
        }

        private int NextMemberBoundary()
        {
            while (_scan < _bytes.Length)
            {
                var relative = _bytes
                    .Span[_scan..]
                    .IndexOf(GzipSignature);

                if (relative < 0)
                {
                    _scan = _bytes.Length;
                    break;
                }

                _scan += relative + 1;
                var candidate = _scan - 9;
                if (candidate > Offset)
                {
                    return candidate;
                }
            }

            return _bytes.Length - 8;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(
            long offset,
            SeekOrigin origin
        ) => throw new NotSupportedException();

        public override void SetLength(
            long value
        ) => throw new NotSupportedException();

        public override void Write(
            byte[] buffer,
            int offset,
            int count
        ) => throw new NotSupportedException();
    }
}
