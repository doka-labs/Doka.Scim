namespace Doka.Scim.Protocol.Search;

/// <summary>Counts the UTF-8 bytes of serialized JSON without a copy of them.</summary>
internal static class ScimJsonByteCount
{
    /// <summary>
    ///     Gets the length that <see cref="JsonSerializer" /> writes for the object with its default options.
    /// </summary>
    internal static int Of(
        JsonObject value
    )
    {
        using var counter = new Counter();
        JsonSerializer.Serialize(counter, value);

        return checked((int)counter.Length);
    }

    /// <summary>Discards what is written to it and keeps its length.</summary>
    private sealed class Counter : Stream
    {
        private long _length;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }

        public override void Write(
            byte[] buffer,
            int offset,
            int count
        ) => _length += count;

        public override void Write(
            ReadOnlySpan<byte> buffer
        ) => _length += buffer.Length;

        public override void Flush() { }

        public override int Read(
            byte[] buffer,
            int offset,
            int count
        ) => throw new NotSupportedException();

        public override long Seek(
            long offset,
            SeekOrigin origin
        ) => throw new NotSupportedException();

        public override void SetLength(
            long value
        ) => throw new NotSupportedException();
    }
}
