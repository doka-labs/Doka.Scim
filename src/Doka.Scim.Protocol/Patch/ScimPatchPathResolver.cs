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

        try
        {
            ReadSelector(path, limits, out _);
            return true;
        }
        catch (ScimProtocolException)
        {
            return false;
        }
    }

    private static ScimValuePathFilter ReadSelector(
        string text,
        ScimFilterLimits limits,
        out string? child
    )
    {
        var closing = text.LastIndexOf(']');
        if (closing < 0)
        {
            throw InvalidPath();
        }

        child = null;
        if (closing != text.Length - 1)
        {
            if (text[closing + 1] != '.')
            {
                throw InvalidPath();
            }

            child = text[(closing + 2)..];
            if (!ScimAttributeName.IsValid(child)
                && !string.Equals(child, ScimAttributeNames.Ref, StringComparison.OrdinalIgnoreCase))
            {
                throw InvalidPath();
            }
        }

        if (!ScimFilterParser.TryParse(text[..(closing + 1)], out var filter, out var error, limits))
        {
            limits.ThrowIfExceeded(error);
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The PATCH selector is invalid.");
        }

        if (filter is not ScimValuePathFilter selected)
        {
            throw InvalidPath();
        }

        if (selected.Path.SubAttribute is not null
            && child is not null)
        {
            throw InvalidPath();
        }

        return selected;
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
