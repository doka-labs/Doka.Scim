namespace Doka.Scim.Protocol.Events;

public sealed partial class ScimSetFeedService
{
    private static string? EventResourceId(
        ScimResourceTypeDefinition? type,
        JsonElement events,
        JsonElement subject,
        string subjectUri
    )
    {
        if (events.TryGetProperty(ScimEventUris.CreateFull, out var created))
        {
            return ScimCreatedResourceIdentity
                .ReadAssignedId(created.GetProperty(ScimEventMembers.Data))
                .GetString();
        }

        if (subject.TryGetProperty(ScimAttributeNames.Id, out var id))
        {
            return id.GetString();
        }

        if (events.TryGetProperty(ScimEventUris.PutFull, out var updated))
        {
            var assigned = ScimCreatedResourceIdentity.ReadAssignedId(updated.GetProperty(ScimEventMembers.Data));
            if (assigned.ValueKind == JsonValueKind.String)
            {
                return assigned.GetString();
            }
        }

        return type is null
            ? null
            : Uri.UnescapeDataString(subjectUri[(subjectUri.LastIndexOf('/') + 1)..]);
    }

    private static bool DescribesFullGroup(
        JsonElement events
    )
    {
        foreach (var item in events.EnumerateObject())
        {
            if (item.Name is not (ScimEventUris.CreateFull or ScimEventUris.PutFull))
            {
                continue;
            }

            foreach (var field in item
                .Value
                .GetProperty(ScimEventMembers.Data)
                .EnumerateObject())
            {
                if (field.Name.Equals(ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase)
                    && field
                        .Value
                        .EnumerateArray()
                        .Any(id => id.ValueEquals(ScimIdentitySchemas.Group.Id)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ScimPushPrerequisites GroupPrerequisites(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition? type,
        string subjectUri,
        string? resourceId,
        JsonElement events
    )
    {
        if (type?.BaseSchema.Id != ScimIdentitySchemas.Group.Id
            && DescribesFullGroup(events))
        {
            type = ScimIdentityResourceTypes.Group;
        }

        if (type is null
            && subjectUri
                .AsSpan(0, subjectUri.LastIndexOf('/'))
                .EndsWith("/Groups", StringComparison.OrdinalIgnoreCase))
        {
            type = ScimIdentityResourceTypes.Group;
        }

        if (type?.BaseSchema.Id != ScimIdentitySchemas.Group.Id)
        {
            return new ScimPushPrerequisites();
        }

        var members = new HashSet<string>(StringComparer.Ordinal);
        var requiresReview = false;
        foreach (var item in events.EnumerateObject())
        {
            if (item.Name is ScimEventUris.CreateFull or ScimEventUris.PutFull)
            {
                requiresReview |= CollectFullMembers(scope, item.Value, members);
            }
            else if (item.Name == ScimEventUris.PatchFull)
            {
                requiresReview |= PatchAddsMembers(item.Value, type);
            }
            else if (item.Name is ScimEventUris.CreateNotice or ScimEventUris.PutNotice or ScimEventUris.PatchNotice)
            {
                requiresReview |= NoticeNamesMembers(item.Value);
            }
        }

        if (resourceId is not null)
        {
            members.Remove(resourceId);
        }

        return new ScimPushPrerequisites
        {
            Resources = members,
            RequiresReview = requiresReview,
        };
    }

    /// <summary>
    ///     Collects the members of a full group representation. Returns true when a member value cannot be
    ///     resolved, so the publication needs a review.
    /// </summary>
    private static bool CollectFullMembers(
        ScimProvisioningScope scope,
        JsonElement change,
        HashSet<string> members
    )
    {
        var values = change
            .GetProperty(ScimEventMembers.Data)
            .EnumerateObject()
            .FirstOrDefault(property => string.Equals(
                property.Name,
                ScimAttributeNames.Members,
                StringComparison.OrdinalIgnoreCase))
            .Value;

        if (values.ValueKind == JsonValueKind.Undefined)
        {
            return false;
        }

        if (values.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        var requiresReview = false;
        foreach (var member in values.EnumerateArray())
        {
            if (member.ValueKind == JsonValueKind.Object
                && ScimMembershipTarget.GetId(scope, member) is { } id)
            {
                members.Add(id);
            }
            else
            {
                requiresReview = true;
            }
        }

        return requiresReview;
    }

    /// <summary>Gets whether a full patch adds or replaces members, or cannot be read.</summary>
    private static bool PatchAddsMembers(
        JsonElement change,
        ScimResourceTypeDefinition type
    )
    {
        try
        {
            var operations = ScimPatchParser.ParseElement(change.GetProperty(ScimEventMembers.Data), type);

            return operations.Any(operation => operation.Action != ScimPatchAction.Remove
                && operation.Assignments.Any(assignment
                    => assignment.Path.SchemaId == ScimIdentitySchemas.Group.Id
                    && assignment.Path.Parent.Name == ScimAttributeNames.Members));
        }
        catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.BadRequest)
        {
            return true;
        }
    }

    /// <summary>Gets whether a notice names the members attribute, or an attribute path that cannot be read.</summary>
    private static bool NoticeNamesMembers(
        JsonElement change
    ) => change
        .GetProperty(ScimEventMembers.Attributes)
        .EnumerateArray()
        .Any(value => !ScimFilterParser.TryParsePath(value.GetRequiredString(), out var path)
            || ((path.Schema is null
                    || string.Equals(path.Schema, ScimIdentitySchemas.Group.Id, StringComparison.OrdinalIgnoreCase))
                && string.Equals(path.Attribute, ScimAttributeNames.Members, StringComparison.OrdinalIgnoreCase)));
}
