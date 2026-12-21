namespace Doka.Scim.Protocol.Filters;

public static partial class ScimFilterParser
{
    private sealed class Frame
    {
        private ScimFilter? _alternatives;
        private ScimFilter? _conjunction;

        public Frame(
            char close,
            bool negated = false,
            ScimFilterPath? path = null
        )
        {
            Close = close;
            Negated = negated;
            Path = path;
        }

        public char Close { get; }
        public bool Negated { get; }
        public ScimFilterPath? Path { get; }
        public bool IsValueFilter { get; private set; }

        public void Add(
            ScimFilter predicate,
            bool canBeValueFilter
        )
        {
            // WHY: RFC 7644 permits a value path inside valFilter through logExp's FILTER operands.
            IsValueFilter = _alternatives is not null || _conjunction is not null || canBeValueFilter;
            _conjunction = _conjunction is null
                ? predicate
                : new ScimLogicalFilter(_conjunction, predicate, true);
        }

        public void EndAlternative()
        {
            _alternatives = Finish();
            _conjunction = null;
        }

        public ScimFilter Finish()
        {
            var conjunction = _conjunction
                ?? throw new InvalidOperationException("A filter frame ends before its first operand.");

            return _alternatives is null
                ? conjunction
                : new ScimLogicalFilter(_alternatives, conjunction, false);
        }
    }
}
