namespace Doka.Scim.Protocol.Patch;

internal static class ScimPatchPathResolver
{
    internal static ScimPatchPath Resolve(
        string text,
        ScimResourceTypeDefinition resource,
        ScimFilterLimits limits,
        bool allowSelector,
        Func<ScimAttributeDefinition, JsonElement, bool>? deferredLiteral = null
    )
    {
        if (FindAssignmentPath(text, resource, limits) is { } plain)
        {
            return plain;
        }

        if (!allowSelector)
        {
            throw InvalidPath();
        }

        var selected = ReadSelector(text, limits, out var child);
        var path = TryBind(text, resource, selected.Path, selected.Predicate, child) ?? throw InvalidPath();
        var list = path.SelectedList;

        // WHY: RFC 7644 section 3.5.2.2 permits a value filter on any multi-valued attribute, so a simple list
        // accepts the "value" selector from every client.
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2.2
        if (!list.MultiValued)
        {
            throw InvalidPath();
        }

        ScimFilterBinder.ValidateSelector(selected.Predicate, list, path.SchemaId, deferredLiteral);

        return path;
    }

    // WHY: A filter value can contain brackets inside its quotes, so the element filter ends at the last bracket.
    internal static string WithoutElementFilter(
        string path
    )
    {
        var open = path.IndexOf('[', StringComparison.Ordinal);
        if (open < 0)
        {
            return path;
        }

        var close = path.LastIndexOf(']');

        return path[..open]
            + (close >= 0
                ? path[(close + 1)..]
                : string.Empty);
    }

    internal static bool IsValidPath(
        string path,
        ScimFilterLimits limits
    )
    {
        if (ScimFilterParser.CheckTextBudget(path, limits) != ScimFilterError.None)
        {
            return false;
        }

        if (ScimFilterParser.TryParsePath(path, out _))
        {
            return true;
        }

        return TryReadSelector(path, limits, out _, out _, out _);
    }

    private static ScimValuePathFilter ReadSelector(
        string text,
        ScimFilterLimits limits,
        out string? child
    )
    {
        if (TryReadSelector(text, limits, out var selected, out child, out var error))
        {
            return selected;
        }

        limits.ThrowIfExceeded(error);

        throw error == ScimFilterError.None
            ? InvalidPath()
            : new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The PATCH selector is invalid.");
    }

    /// <summary>Reads a path with a value selector and an optional sub-attribute after it.</summary>
    /// <param name="text">The path.</param>
    /// <param name="limits">The filter limits.</param>
    /// <param name="selected">The selector, or null when the text is no such path.</param>
    /// <param name="child">The sub-attribute after the selector, or null.</param>
    /// <param name="error">The error of the filter itself, or none when the form around it is wrong.</param>
    private static bool TryReadSelector(
        string text,
        ScimFilterLimits limits,
        [NotNullWhen(true)] out ScimValuePathFilter? selected,
        out string? child,
        out ScimFilterError error
    )
    {
        selected = null;
        child = null;
        error = ScimFilterError.None;
        var closing = text.LastIndexOf(']');
        if (closing < 0)
        {
            return false;
        }

        if (closing != text.Length - 1)
        {
            if (text[closing + 1] != '.')
            {
                return false;
            }

            child = text[(closing + 2)..];
            if (!ScimAttributeName.IsValid(child)
                && !string.Equals(child, ScimAttributeNames.Ref, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!ScimFilterParser.TryParse(text[..(closing + 1)], out var filter, out error, limits)
            || filter is not ScimValuePathFilter candidate
            || (candidate.Path.SubAttribute is not null && child is not null))
        {
            return false;
        }

        selected = candidate;

        return true;
    }

    internal static ScimPatchPath? FindAssignmentPath(
        string text,
        ScimResourceTypeDefinition resource,
        ScimFilterLimits limits
    )
    {
        limits.ThrowIfExceeded(ScimFilterParser.CheckTextBudget(text, limits));

        return ScimFilterParser.TryParsePath(text, out var plain)
            ? TryBind(text, resource, plain, null, null)
            : null;
    }

    private static ScimPatchPath? TryBind(
        string expression,
        ScimResourceTypeDefinition resource,
        ScimFilterPath parsed,
        ScimFilter? selector,
        string? suffix
    )
    {
        string id;
        ScimAttributeDefinition? parent;
        if (ScimDeviceSchemas.TryGetPairingSchema(resource, parsed.Schema, out _, out var pairing))
        {
            if (!pairing.TryGetAttribute(parsed.Attribute, out parent))
            {
                return null;
            }

            id = pairing.Id;
        }
        else
        {
            var schema = parsed.ResolveSchema(resource);
            if (schema is null
                || !resource.TryResolveAttribute(schema.Id, parsed.Attribute, null, out parent))
            {
                return null;
            }

            id = schema.Id;
        }

        ScimAttributeDefinition? child = null;
        var childName = suffix ?? parsed.SubAttribute;
        if ((parsed.SubAttribute is not null && suffix is not null)
            || (childName is not null && !parent.TryGetSubAttribute(childName, out child)))
        {
            return null;
        }

        return new ScimPatchPath(
            expression,
            id,
            parent,
            selector,
            child,
            parsed.SubAttribute is not null && selector is not null);
    }

    private static ScimProtocolException InvalidPath() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidPath,
        "The PATCH path is invalid for this resource type.");
}
