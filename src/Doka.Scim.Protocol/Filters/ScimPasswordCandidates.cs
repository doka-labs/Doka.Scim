namespace Doka.Scim.Protocol.Filters;

/// <summary>Counts syntactic User.password equality candidates before evaluation or optimization.</summary>
[PublicAPI]
public static class ScimPasswordCandidates
{
    /// <summary>Counts each valid string equality on the core User password, including repetitions.</summary>
    public static int Count(
        ScimFilter? filter,
        ScimResourceTypeDefinition type
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        if (filter is null
            || type.BaseSchema.Id != ScimIdentitySchemas.User.Id)
        {
            return 0;
        }

        var pending = new Stack<ScimFilter>();
        pending.Push(filter);
        var cost = 0;
        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                case ScimLogicalFilter group:
                    pending.Push(group.Left);
                    pending.Push(group.Right);
                    break;
                case ScimNegatedFilter negated:
                    pending.Push(negated.Operand);
                    break;
                case ScimAttributeFilter
                    {
                        Operation: ScimFilterOperator.Equal,
                        Literal.ValueKind: JsonValueKind.String,
                        Path.SubAttribute: null,
                    } atom when (atom.Path.Schema is null
                        || type.BaseSchema.Id.Equals(atom.Path.Schema, StringComparison.OrdinalIgnoreCase))
                    && type.TryResolveAttribute(atom.Path.Schema, atom.Path.Attribute, null, out var field)
                    && field.Name == ScimAttributeNames.Password:
                    cost++;
                    break;
            }
        }

        return cost;
    }

    // WHY: No store ships the protected index a comparison needs, so RFC 7644 table 9 names the answer: the attribute
    // and comparison combination is not supported.
    // https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12
    internal static ScimProtocolException Unsupported() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidFilter,
        "The provider does not support filtering by password.");
}
