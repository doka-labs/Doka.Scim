namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimPrivateReplacementOwners
{
    private readonly Dictionary<JsonElement, (int?[] Targets, HashSet<int> Ambiguous)> _destinations = [];
    private readonly ScimProvisioningScope _scope;
    private readonly ScimResourceTypeDefinition _type;
    private ScimFilterEvaluator? _evaluator;

    public ScimPrivateReplacementOwners(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        _scope = scope;
        _type = type;
    }

    internal string? Rebind(
        ScimSchemaDefinition schema,
        JsonElement before,
        JsonElement after,
        string pointer
    )
    {
        ScimAttributeDefinition? field = null;
        var parts = pointer[1..]
            .Split('/');

        for (var i = 0; i < parts.Length - 1; i++)
        {
            var member = parts[i]
                .Replace("~1", "/", StringComparison.Ordinal)
                .Replace("~0", "~", StringComparison.Ordinal);

            if (before.ValueKind == JsonValueKind.Array)
            {
                if (field is null
                    || after.ValueKind != JsonValueKind.Array
                    || !ScimJsonInput.TryParseArrayIndex(member, out var index)
                    || index >= before.GetArrayLength())
                {
                    return null;
                }

                var (targets, ambiguous) = Destinations(field, before, after);
                if (ambiguous.Contains(index))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidValue,
                        "The replacement cannot determine which element owns the protected attributes.");
                }

                if (targets[index] is not { } target)
                {
                    return null;
                }

                before = before[index];
                after = after[target];
                parts[i] = target.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                if (before.ValueKind != JsonValueKind.Object
                    || after.ValueKind != JsonValueKind.Object
                    || !before.TryGetProperty(member, out before)
                    || !after.TryGetProperty(member, out after))
                {
                    return null;
                }

                if (i == 0
                    && member == schema.Id)
                {
                    continue;
                }

                // WHY: The receiver is also the out target; the explicit branch keeps that reassignment visible.
                // ReSharper disable once MergeConditionalExpression
                if (!(field is null
                    ? schema.TryGetAttribute(member, out field)
                    : field.TryGetSubAttribute(member, out field)))
                {
                    throw new InvalidOperationException(
                        "The private field owner is absent from the registered schema.");
                }
            }
        }

        return "/" + string.Join('/', parts);
    }

    private (int?[] Targets, HashSet<int> Ambiguous) Destinations(
        ScimAttributeDefinition field,
        JsonElement before,
        JsonElement after
    )
    {
        if (_destinations.TryGetValue(before, out var destinations))
        {
            return destinations;
        }

        _evaluator ??= new ScimFilterEvaluator(
            null,
            _scope.ServiceBase,
            ScimTypedScalarPredicate.ReferenceTypes(_type, _scope.EffectiveReferenceTypes));

        HashSet<int> ambiguous = [];
        var sources = ScimReplacementOwners.Resolve(
            field,
            before,
            after,
            _evaluator,
            unmatchedOnAmbiguity: true,
            ambiguousPrevious: ambiguous);

        destinations = (new int?[before.GetArrayLength()], ambiguous);
        for (var destination = 0; destination < sources.Length; destination++)
        {
            if (sources[destination] is { } source)
            {
                destinations.Targets[source] = destination;
            }
        }

        _destinations.Add(before, destinations);

        return destinations;
    }
}
