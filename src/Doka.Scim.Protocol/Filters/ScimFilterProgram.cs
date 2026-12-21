namespace Doka.Scim.Protocol.Filters;

internal sealed class ScimFilterProgram
{
    private readonly ScimFilterInstruction[] _code;

    public ScimFilterProgram(
        ScimFilterInstruction[] code
    )
    {
        _code = code;
    }

    internal bool Evaluate(
        JsonElement subject
    )
    {
        var values = new Stack<bool>();
        var loops = new Stack<(JsonElement Parent, IEnumerator<JsonElement> Elements)>();
        var pc = 0;
        try
        {
            while (pc < _code.Length)
            {
                var instruction = _code[pc++];
                switch (instruction.Code)
                {
                    case ScimFilterCode.Undefined:
                        values.Push(false);
                        break;
                    case ScimFilterCode.Test:
                        values.Push(Test(instruction, subject));
                        break;
                    case ScimFilterCode.Not:
                        values.Push(!values.Pop());
                        break;
                    case ScimFilterCode.And:
                        values.Push(values.Pop() & values.Pop());
                        break;
                    case ScimFilterCode.Or:
                        values.Push(values.Pop() | values.Pop());
                        break;
                    case ScimFilterCode.BeginElements:
                        {
                            var elements = instruction
                                .Path
                                ?.Values(subject)
                                .GetEnumerator();

                            if (elements is null
                                || !elements.MoveNext())
                            {
                                elements?.Dispose();
                                values.Push(false);
                                pc = instruction.Jump;
                            }
                            else
                            {
                                loops.Push((subject, elements));
                                subject = elements.Current;
                            }

                            break;
                        }
                    case ScimFilterCode.EndElements:
                        {
                            var loop = loops.Peek();
                            var matched = values.Pop();
                            if (!matched
                                && loop.Elements.MoveNext())
                            {
                                subject = loop.Elements.Current;
                                pc = instruction.Jump;
                            }
                            else
                            {
                                loops
                                    .Pop()
                                    .Elements
                                    .Dispose();

                                subject = loop.Parent;
                                values.Push(matched);
                            }

                            break;
                        }
                    default:
                        throw new InvalidOperationException("The filter program contains an unknown instruction.");
                }
            }

            return values.Pop();
        }
        finally
        {
            while (loops.TryPop(out var loop))
            {
                loop.Elements.Dispose();
            }
        }
    }

    private static bool Test(
        ScimFilterInstruction instruction,
        JsonElement subject
    )
    {
        if (instruction is not { Path: { } path, Match: { } match })
        {
            throw new InvalidOperationException("A filter test instruction lacks its path or comparison.");
        }

        var values = path.Values(subject);
        if (instruction.UnassignedMatches)
        {
            return values.All(ScimScalarComparison.IsUnassigned);
        }

        return values.Any(value => !ScimScalarComparison.IsUnassigned(value) && match(value));
    }
}
