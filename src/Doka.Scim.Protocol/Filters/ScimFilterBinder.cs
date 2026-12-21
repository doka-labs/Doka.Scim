namespace Doka.Scim.Protocol.Filters;

/// <summary>Validates value-path predicates against the selected element schema before candidate enumeration.</summary>
[PublicAPI]
public static class ScimFilterBinder
{
    internal static bool IsUndefinedChild(
        ScimFilter node,
        ScimAttributeDefinition parent,
        string? schema
    )
    {
        var path = node switch
        {
            ScimAttributeFilter atom => atom.Path, ScimValuePathFilter list => list.Path, _ => null,
        };

        return path is not null && IsUndefinedChild(path, parent, schema);
    }

    internal static bool IsUndefinedChild(
        ScimFilterPath path,
        ScimAttributeDefinition parent,
        string? schema
    ) => parent.Type == ScimAttributeType.Complex
        && (path.Schema is null || string.Equals(path.Schema, schema, StringComparison.OrdinalIgnoreCase))
        && (!parent.TryGetSubAttribute(path.Attribute, out var child)
            || (path.SubAttribute is not null && !child.TryGetSubAttribute(path.SubAttribute, out _)));

    /// <summary>Checks every branch of an element selector within its declared schema.</summary>
    /// <param name="predicate">The selector inside the outer brackets.</param>
    /// <param name="target">The schema attribute whose elements will be selected.</param>
    /// <param name="schemaId">The declaring schema identity for a qualified complex-element path.</param>
    public static void ValidateSelector(
        ScimFilter predicate,
        ScimAttributeDefinition target,
        string? schemaId = null
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(target);

        ValidateSelector(predicate, target, schemaId, null);
    }

    internal static void ValidateSelector(
        ScimFilter predicate,
        ScimAttributeDefinition target,
        string? schemaId,
        Func<ScimAttributeDefinition, JsonElement, bool>? deferredLiteral
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(target);
        if (!target.MultiValued)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidPath,
                "The target does not permit an element selector.");
        }

        var pending = new Stack<(ScimFilter Predicate, ScimAttributeDefinition Scope)>();
        pending.Push((predicate, target));
        while (pending.TryPop(out var entry))
        {
            switch (entry.Predicate)
            {
                case ScimLogicalFilter logical:
                    pending.Push((logical.Right, entry.Scope));
                    pending.Push((logical.Left, entry.Scope));
                    break;
                case ScimNegatedFilter negated:
                    pending.Push((negated.Operand, entry.Scope));
                    break;
                case ScimValuePathFilter nested:
                    var element = ResolveSelectorField(nested.Path, entry.Scope, schemaId, out _);
                    if (entry.Scope.Type != ScimAttributeType.Complex
                        || !element.MultiValued
                        || element.Type != ScimAttributeType.Complex)
                    {
                        throw InvalidFilter();
                    }

                    pending.Push((nested.Predicate, element));
                    break;
                case ScimAttributeFilter atom:
                    ValidatePredicate(
                        atom,
                        ResolveSelectorField(atom.Path, entry.Scope, schemaId, out _),
                        deferredLiteral);

                    break;
            }
        }
    }

    internal static ScimAttributeDefinition ResolveSelectorField(
        ScimFilterPath path,
        ScimAttributeDefinition scope,
        string? schemaId,
        out ScimAttributeDefinition? parent
    )
    {
        parent = null;
        if (scope.Type != ScimAttributeType.Complex)
        {
            if (path.Schema is null
                && path.SubAttribute is null
                && path.Attribute.Equals(ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase))
            {
                return scope;
            }

            throw InvalidFilter();
        }

        if ((path.Schema is not null && !string.Equals(path.Schema, schemaId, StringComparison.OrdinalIgnoreCase))
            || !scope.TryGetSubAttribute(path.Attribute, out var attribute))
        {
            throw InvalidFilter();
        }

        if (path.SubAttribute is null)
        {
            parent = scope;
            return attribute;
        }

        parent = attribute;

        return attribute.TryGetSubAttribute(path.SubAttribute, out var child)
            ? child
            : throw InvalidFilter();
    }

    internal static void ValidatePredicate(
        ScimAttributeFilter predicate,
        ScimAttributeDefinition attribute,
        Func<ScimAttributeDefinition, JsonElement, bool>? deferredLiteral = null
    )
    {
        if (predicate.Operation == ScimFilterOperator.Present)
        {
            return;
        }

        var equality = predicate.Operation is ScimFilterOperator.Equal or ScimFilterOperator.NotEqual;
        if (predicate.Literal.ValueKind == JsonValueKind.Null && equality)
        {
            return;
        }

        var substring = predicate.Operation is ScimFilterOperator.StartsWith
            or ScimFilterOperator.EndsWith
            or ScimFilterOperator.Contains;

        var allowsOperator = attribute.Type switch
        {
            ScimAttributeType.Boolean => equality,
            ScimAttributeType.Binary => equality || substring,
            ScimAttributeType.FractionalNumber
                or ScimAttributeType.WholeNumber
                or ScimAttributeType.DateTime => !substring,
            ScimAttributeType.Text or ScimAttributeType.Reference => true,
            _ => false,
        };

        // WHY: A substring of a valid URI need not itself be a complete reference.
        var validLiteral = substring && attribute.Type == ScimAttributeType.Reference
            ? predicate.Literal.ValueKind == JsonValueKind.String
            : ScimPrimitiveValue.IsValid(attribute, predicate.Literal)
            || deferredLiteral?.Invoke(attribute, predicate.Literal) == true;

        if (!allowsOperator
            || !validLiteral)
        {
            throw InvalidFilter();
        }
    }

    private static ScimProtocolException InvalidFilter() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidFilter,
        "The selector is incompatible with its element schema.");
}
