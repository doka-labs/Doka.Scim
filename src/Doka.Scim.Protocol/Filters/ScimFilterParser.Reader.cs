namespace Doka.Scim.Protocol.Filters;

public static partial class ScimFilterParser
{
    private sealed class Reader
    {
        private readonly bool _elementComparison;
        private readonly ScimFilterLimits _limits;
        private readonly Stack<Frame> _parents = new();
        private readonly string _text;
        private int _conditions;
        private int _position;

        public Reader(
            string text,
            ScimFilterLimits limits,
            bool elementComparison
        )
        {
            _text = text;
            _limits = limits;
            _elementComparison = elementComparison;
        }

        private ReadOnlySpan<char> Remaining => _text.AsSpan(_position);

        public bool Parse(
            [NotNullWhen(true)] out ScimFilter? result,
            out ScimFilterError error
        )
        {
            var frame = new Frame('\0');
            var needsOperand = true;
            result = null;
            error = ScimFilterError.InvalidFilter;
            while (true)
            {
                if (needsOperand)
                {
                    if (TryOpenGroup(out var negated))
                    {
                        if (!Enter(ref frame, new Frame(')', negated), out error))
                        {
                            return false;
                        }

                        continue;
                    }

                    if (!ReadPath(out var path))
                    {
                        return false;
                    }

                    if (Consume("["))
                    {
                        if (!Enter(ref frame, new Frame(']', path: path), out error))
                        {
                            return false;
                        }

                        continue;
                    }

                    if (!ReadPredicate(path, out var predicate, out error))
                    {
                        return false;
                    }

                    frame.Add(predicate, true);
                    needsOperand = false;
                    continue;
                }

                if (Remaining.IsEmpty)
                {
                    if (_parents.Count != 0)
                    {
                        return false;
                    }

                    result = frame.Finish();
                    error = ScimFilterError.None;

                    return true;
                }

                if (_parents.Count > 0
                    && Remaining[0] == frame.Close)
                {
                    if (frame.Path is not null
                        && !frame.IsValueFilter)
                    {
                        return false;
                    }

                    _position++;
                    var inner = frame.Finish();
                    if (frame.Path is not null)
                    {
                        if (!ReadElementComparison(frame.Path, ref inner, out error))
                        {
                            return false;
                        }

                        inner = new ScimValuePathFilter(frame.Path, inner);
                    }
                    else if (frame.Negated)
                    {
                        inner = new ScimNegatedFilter(inner);
                    }

                    var isValueFilter = frame.Path is null && frame.IsValueFilter;
                    frame = _parents.Pop();
                    frame.Add(inner, isValueFilter);
                    continue;
                }

                if (Consume(" or "))
                {
                    frame.EndAlternative();
                }
                else if (!Consume(" and "))
                {
                    return false;
                }

                needsOperand = true;
            }
        }

        // WHY: The filter grammar of RFC 7644 ends a value path at its bracket; only a PATCH path may name a
        // sub-attribute after it. Microsoft documents the comparison after the bracket as the query of an Entra
        // connection that matches users by email address, so it is read as one more condition on the same element.
        // https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.2
        // https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups
        private bool ReadElementComparison(
            ScimFilterPath element,
            ref ScimFilter selector,
            out ScimFilterError error
        )
        {
            // WHY: The caller reports this error when a later part of the filter is malformed.
            error = ScimFilterError.InvalidFilter;
            if (!_elementComparison
                || !Consume("."))
            {
                return true;
            }

            if (element.SubAttribute is not null
                || !ReadPath(out var path)
                || path is not { Schema: null, SubAttribute: null }
                || !ReadPredicate(path, out var comparison, out error))
            {
                return false;
            }

            if (comparison.Operation != ScimFilterOperator.Equal)
            {
                return false;
            }

            selector = new ScimLogicalFilter(selector, comparison, true);

            return true;
        }

        private bool TryOpenGroup(
            out bool negated
        )
        {
            negated = Consume("not(") || Consume("not (");
            return negated || Consume("(");
        }

        private bool Enter(
            ref Frame current,
            Frame child,
            out ScimFilterError error
        )
        {
            error = ScimFilterError.InvalidFilter;
            if (_parents.Count >= _limits.MaximumDepth)
            {
                error = ScimFilterError.DepthLimit;
                return false;
            }

            _parents.Push(current);
            current = child;

            return true;
        }

        private bool Consume(
            string token
        )
        {
            if (Remaining.Length < token.Length
                || !Ascii.EqualsIgnoreCase(Remaining[..token.Length], token))
            {
                return false;
            }

            _position += token.Length;

            return true;
        }

        private bool ReadPath(
            [NotNullWhen(true)] out ScimFilterPath? path
        )
        {
            var start = _position;
            while (_position < _text.Length
                && _text[_position] != ' ')
            {
                if (_text[_position] == '[')
                {
                    // WHY: An IP-literal in the authority of a qualified schema URI is part of the name token.
                    var prefix = _text.AsSpan(start, _position - start);
                    if (!prefix.EndsWith("//", StringComparison.Ordinal)
                        && !prefix.EndsWith("@", StringComparison.Ordinal))
                    {
                        break;
                    }

                    var closing = _text.IndexOf(']', _position);
                    if (closing < 0)
                    {
                        break;
                    }

                    _position = closing;
                }

                _position++;
            }

            return TryParsePath(_text[start.._position], out path);
        }

        private bool ReadPredicate(
            ScimFilterPath path,
            [NotNullWhen(true)] out ScimAttributeFilter? predicate,
            out ScimFilterError error
        )
        {
            predicate = null;
            error = ScimFilterError.InvalidFilter;
            if (!Consume(" ")
                || Remaining.Length < 2
                || !Ascii.IsValid(Remaining[..2]))
            {
                return false;
            }

            var operation = Remaining[..2]
                    .ToString()
                    .ToUpperInvariant() switch
                {
                    "PR" => ScimFilterOperator.Present,
                    "EQ" => ScimFilterOperator.Equal,
                    "NE" => ScimFilterOperator.NotEqual,
                    "CO" => ScimFilterOperator.Contains,
                    "SW" => ScimFilterOperator.StartsWith,
                    "EW" => ScimFilterOperator.EndsWith,
                    "GT" => ScimFilterOperator.GreaterThan,
                    "GE" => ScimFilterOperator.GreaterThanOrEqual,
                    "LT" => ScimFilterOperator.LessThan,
                    "LE" => ScimFilterOperator.LessThanOrEqual,
                    _ => (ScimFilterOperator?)null,
                };

            if (operation is null)
            {
                return false;
            }

            _position += 2;
            if (++_conditions > _limits.MaximumConditions)
            {
                error = ScimFilterError.ConditionLimit;
                return false;
            }

            JsonElement value = default;
            if (operation != ScimFilterOperator.Present
                && (!Consume(" ") || !ReadScalar(out value)))
            {
                return false;
            }

            predicate = new ScimAttributeFilter(path, operation.Value, value);

            return true;
        }

        private bool ReadScalar(
            out JsonElement literal
        )
        {
            literal = default;
            if (Remaining.IsEmpty)
            {
                return false;
            }

            var start = _position;
            if (_text[_position] == '"')
            {
                _position++;
                while (_position < _text.Length)
                {
                    var current = _text[_position++];
                    if (current == '"')
                    {
                        break;
                    }

                    if (current == '\\'
                        && _position < _text.Length)
                    {
                        _position++;
                    }
                }
            }
            else
            {
                while (_position < _text.Length
                    && _text[_position] is not (' ' or ')' or ']'))
                {
                    if (!char.IsAsciiLetterOrDigit(_text[_position])
                        && _text[_position] is not ('-' or '+' or '.'))
                    {
                        return false;
                    }

                    _position++;
                }
            }

            try
            {
                using var document = JsonDocument.Parse(_text.AsMemory(start, _position - start));
                if (document.RootElement.ValueKind == JsonValueKind.String)
                {
                    _ = document.RootElement.GetString();
                }

                literal = document.RootElement.Clone();

                return true;
            }
            catch (JsonException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                // WHY: A syntactically valid JSON escape can still contain an unpaired surrogate.
                return false;
            }
        }
    }
}
