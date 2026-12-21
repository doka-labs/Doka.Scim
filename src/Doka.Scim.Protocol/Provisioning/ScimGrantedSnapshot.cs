namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimGrantedSnapshot
{
    private static readonly ConditionalWeakTable<ScimResourceSnapshot, RelatedGrant> s_checked = new();

    internal static bool CanIdentify(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    ) => scope.CanReadField(type.BaseSchema.Id, ScimAttributeNames.Id)
        && scope.CanReadField(type.BaseSchema.Id, ScimAttributeNames.Schemas);

    internal static void RequireIdentity(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        if (!CanIdentify(scope, type))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Resource access denied.");
        }
    }

    internal static ScimResourceSnapshot Project(
        ScimResourceSnapshot snapshot,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        RequireIdentity(scope, type);
        var document = RequiresRelationshipCheck(snapshot, scope)
            ? JsonSerializer.SerializeToElement(ScimMembershipTarget.ReadDocument(snapshot.Resource, type, scope))
            : snapshot.Resource;

        var selected = new ScimResourceProjection(type, scope).Apply(document);
        ScimChannelElements.Hide(scope, type, selected);

        return WithCheckedRelationships(
            snapshot with { Resource = JsonSerializer.SerializeToElement(selected) },
            scope);
    }

    internal static ScimResourceSnapshot WithCheckedRelationships(
        ScimResourceSnapshot snapshot,
        ScimProvisioningScope scope
    )
    {
        if (scope.RelatedIds is { } ids)
        {
            s_checked.Add(snapshot, new RelatedGrant(scope.TenantId, scope.SourceId, scope.ActorId, ids));
        }

        return snapshot;
    }

    internal static ScimResourceSnapshot WithRedactedFields(
        ScimResourceSnapshot original,
        JsonElement document
    ) => WithView(original, document, original.Revision);

    /// <summary>
    ///     Returns the snapshot with another document and revision, keeping the relationship check of the original.
    /// </summary>
    internal static ScimResourceSnapshot WithView(
        ScimResourceSnapshot original,
        JsonElement document,
        long revision
    )
    {
        var view = new ScimResourceSnapshot(document, revision);

        if (s_checked.TryGetValue(original, out var grant))
        {
            s_checked.Add(view, grant);
        }

        return view;
    }

    internal static JsonObject ReadDocument(
        ScimResourceSnapshot snapshot,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        var document = RequiresRelationshipCheck(snapshot, scope)
            ? ScimMembershipTarget.ReadDocument(snapshot.Resource, type, scope)
            : JsonObject.Create(snapshot.Resource)
            ?? throw new InvalidOperationException("Expected a resource object.");

        ScimChannelElements.Hide(scope, type, document);

        return document;
    }

    // WHY: The authorized view may omit value and $ref while still permitting display.
    private static bool RequiresRelationshipCheck(
        ScimResourceSnapshot snapshot,
        ScimProvisioningScope scope
    ) => scope.RelatedIds is { } ids
        && !(s_checked.TryGetValue(snapshot, out var grant)
            && grant.TenantId == scope.TenantId
            && grant.SourceId == scope.SourceId
            && grant.ActorId == scope.ActorId
            && grant.Ids.SetEquals(ids));

    private sealed record RelatedGrant(
        string TenantId,
        string SourceId,
        string ActorId,
        ImmutableHashSet<string> Ids
    );
}
