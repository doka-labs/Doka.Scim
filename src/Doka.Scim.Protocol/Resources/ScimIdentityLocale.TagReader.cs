namespace Doka.Scim.Protocol.Resources;

internal static partial class ScimIdentityLocale
{
    private ref struct TagReader
    {
        private ReadOnlySpan<char> _remaining;

        public TagReader(
            ReadOnlySpan<char> source
        )
        {
            _remaining = source;
        }

        internal readonly ReadOnlySpan<char> Current
        {
            get
            {
                var end = _remaining.IndexOf('-');

                return end < 0
                    ? _remaining
                    : _remaining[..end];
            }
        }

        private void Advance(
            int length
        ) => _remaining = length == _remaining.Length
            ? []
            : _remaining[(length + 1)..];

        internal string Take()
        {
            var current = Current;
            Advance(current.Length);

            return current.ToString();
        }

        internal bool ConsumeAlphanumeric()
        {
            var token = Current;
            if (token.Length is < 1 or > 8)
            {
                return false;
            }

            foreach (var ch in token)
            {
                if (!char.IsAsciiLetterOrDigit(ch))
                {
                    return false;
                }
            }

            Advance(token.Length);

            return true;
        }

        internal bool PrivateTail()
        {
            if (Current.IsEmpty)
            {
                return false;
            }

            while (!Current.IsEmpty)
            {
                if (!ConsumeAlphanumeric())
                {
                    return false;
                }
            }

            return true;
        }
    }
}
