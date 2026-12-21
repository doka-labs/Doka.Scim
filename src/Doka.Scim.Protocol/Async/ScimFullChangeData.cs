namespace Doka.Scim.Protocol.Async;

internal static class ScimFullChangeData
{
    private static readonly ScimSetEventPolicy s_defaults = new();

    internal static bool Matches(
        JsonElement data,
        bool patch,
        ScimSetEventPolicy? policy,
        string? subjectId = null
    )
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        JsonElement schemas = default;
        JsonElement operations = default;
        var hasId = false;
        foreach (var member in data.EnumerateObject())
        {
            if (string.Equals(member.Name, ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase))
            {
                if (schemas.ValueKind != JsonValueKind.Undefined)
                {
                    return false;
                }

                schemas = member.Value;
            }
            else if (!patch
                && string.Equals(member.Name, ScimAttributeNames.Id, StringComparison.OrdinalIgnoreCase))
            {
                if (hasId
                    || member.Value.ValueKind != JsonValueKind.String
                    || !ScimResourceIdentifier.IsResourceId(member.Value.GetString())
                    || (subjectId is not null && !member.Value.ValueEquals(subjectId)))
                {
                    return false;
                }

                hasId = true;
            }
            else if (patch
                && string.Equals(member.Name, ScimMessageMembers.Operations, StringComparison.OrdinalIgnoreCase))
            {
                if (operations.ValueKind != JsonValueKind.Undefined)
                {
                    return false;
                }

                operations = member.Value;
            }
        }

        if (!ValidSchemas(schemas, patch))
        {
            return false;
        }

        if (!patch)
        {
            return true;
        }

        return ValidPatchOperations(operations, policy ?? s_defaults);
    }

    private static bool ValidPatchOperations(
        JsonElement operations,
        ScimSetEventPolicy policy
    )
    {
        if (operations.ValueKind != JsonValueKind.Array
            || operations.GetArrayLength() == 0
            || operations.GetArrayLength() > policy.MaximumPatchOperations)
        {
            return false;
        }

        try
        {
            foreach (var operation in operations.EnumerateArray())
            {
                var action = ScimPatchParser.ReadFields(operation, out var path, out var value);
                if (path.ValueKind == JsonValueKind.Undefined)
                {
                    if (action == ScimPatchAction.Remove
                        || value.ValueKind != JsonValueKind.Object)
                    {
                        return false;
                    }
                }
                else
                {
                    if (path.ValueKind != JsonValueKind.String
                        || (action != ScimPatchAction.Remove && value.ValueKind == JsonValueKind.Undefined))
                    {
                        return false;
                    }

                    var text = path.GetRequiredString();
                    if (!ScimPatchPathResolver.IsValidPath(text, policy.PatchPathLimits))
                    {
                        return false;
                    }
                }
            }
        }
        catch (ScimProtocolException)
        {
            return false;
        }

        return true;
    }

    internal static bool ValidSchemas(
        JsonElement schemas,
        bool patch
    )
    {
        if (schemas.ValueKind != JsonValueKind.Array
            || schemas.GetArrayLength() == 0)
        {
            return false;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in schemas.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String
                || item.GetString() is not { } id
                || !Uri.IsWellFormedUriString(id, UriKind.Absolute)
                || !ids.Add(id))
            {
                return false;
            }
        }

        return ids.Contains(ScimMessageUris.PatchOp) == patch;
    }
}
