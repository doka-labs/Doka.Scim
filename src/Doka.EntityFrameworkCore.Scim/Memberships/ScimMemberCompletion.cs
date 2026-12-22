namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Completes the group members of a write with the type and location of the resources they name.</summary>
internal static class ScimMemberCompletion
{
    // WHY: RFC 7643 section 2.4 asks the provider to canonicalize a multi-valued attribute by returning its "type"
    // when appropriate, and section 4.2 describes "$ref" as the URI of the member resource. A member names exactly
    // one resource of the inventory, so its resource type and location are known. They are supplied before the
    // write is versioned, journaled and returned, so every representation of the group carries them. Only a member
    // sent with its "value" is completed: a member sent by "$ref" alone already carries its reference and stays
    // concealed from a caller who cannot read references. A member that names no resource stays as sent and fails
    // the membership validation.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-2.4
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-4.2
    internal static async Task<bool> SupplyAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord owner,
        JsonObject body,
        CancellationToken cancellationToken
    )
    {
        if (ScimMembershipTarget.FieldForSchema(type.BaseSchema.Id) != ScimAttributeNames.Members
            || body[ScimAttributeNames.Members] is not JsonArray members)
        {
            return false;
        }

        var incomplete = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        foreach (var member in members.OfType<JsonObject>())
        {
            if ((member.ContainsKey(ScimAttributeNames.Type) && member.ContainsKey(ScimAttributeNames.Ref))
                || member[ScimAttributeNames.Value] is not JsonValue value
                || !value.TryGetValue<string>(out var id))
            {
                continue;
            }

            var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);
            if (!incomplete.TryGetValue(key, out var list))
            {
                list = [];
                incomplete.Add(key, list);
            }

            list.Add(member);
        }

        if (incomplete.Count == 0)
        {
            return false;
        }

        var keys = incomplete.Keys.ToArray();
        var targets = await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.InventoryDigest == owner.InventoryDigest && keys.Contains(row.StorageKey))
            .Select(row => new
            {
                row.StorageKey,
                row.Id,
                row.ResourceType,
                row.ResourceEndpoint,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var target in targets)
        {
            // WHY: A reference resolves only against the trusted service base; without one the type alone is known.
            var reference = scope.ServiceBase is { } root
                ? root.AbsoluteUri.TrimEnd('/')
                + "/"
                + target.ResourceEndpoint.Trim('/')
                + "/"
                + Uri.EscapeDataString(target.Id)
                : null;

            foreach (var member in incomplete[target.StorageKey])
            {
                member.TryAdd(ScimAttributeNames.Type, target.ResourceType);
                if (reference is not null)
                {
                    member.TryAdd(ScimAttributeNames.Ref, reference);
                }
            }
        }

        return targets.Count != 0;
    }
}
