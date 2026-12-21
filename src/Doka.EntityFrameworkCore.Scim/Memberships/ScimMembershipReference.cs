namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimMembershipReference
{
    internal static bool Applies(
        ScimIdentitySearchRequest request,
        ScimFilterPath path
    )
    {
        var type = request.ResourceType;
        if (path.Schema is not null
            && !string.Equals(path.Schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(
            path.Attribute,
            ScimMembershipTarget.FieldForSchema(type.BaseSchema.Id),
            StringComparison.OrdinalIgnoreCase);
    }

    internal static Dictionary<string, ScimGroupMemberRecord> Parse(
        ScimProvisioningScope scope,
        ScimResourceRecord owner,
        JsonElement after
    )
    {
        var result = new Dictionary<string, ScimGroupMemberRecord>(StringComparer.Ordinal);
        if (after.ValueKind == JsonValueKind.Undefined
            || !after.TryGetProperty(ScimAttributeNames.Members, out var members)
            || members.ValueKind == JsonValueKind.Null)
        {
            return result;
        }

        foreach (var member in members.EnumerateArray())
        {
            var identity = ScimMembershipTarget.ReadIdentity(scope, member, true);
            var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, identity.Id ?? throw Invalid());
            if (!result.TryAdd(
                key,
                new ScimGroupMemberRecord(
                    inventoryDigest: owner.InventoryDigest,
                    groupKey: owner.StorageKey,
                    memberKey: key)
                {
                    Position = result.Count,
                    Value = identity.Value,
                    Type = identity.Type,
                    Display = Text(member, ScimAttributeNames.Display),
                    Reference = identity.Reference,
                }))
            {
                throw Invalid();
            }
        }

        return result;
    }

    internal static string? MemberId(
        ScimProvisioningScope scope,
        JsonElement member
    ) => ScimMembershipTarget.GetId(scope, member);

    internal static void Validate(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition group,
        ScimGroupMemberRecord edge,
        ScimResourceRecord target
    )
    {
        var reference = edge.Reference is null
            ? default
            : ScimMembershipTarget.Resolve(scope, edge.Reference);

        if (scope.TenantId != target.TenantId
            || scope.SourceId != target.SourceId
            || (edge.Value ?? reference.Id) != target.Id
            || ScimMembershipTarget.FieldForSchema(target.BaseSchemaId) is null
            || !group.TryResolveAttribute(null, ScimAttributeNames.Members, ScimAttributeNames.Ref, out var allowed)
            || !allowed.ReferenceTypes.Contains(target.ResourceType)
            || (edge.Type is not null
                && !ScimMembershipTarget.MatchesMemberType(
                    scope,
                    edge.Type,
                    target.ResourceType,
                    group.TryResolveAttribute(
                        null,
                        ScimAttributeNames.Members,
                        ScimAttributeNames.Type,
                        out var typeField)
                    && typeField.CaseExact == true))
            || (reference.Type is not null && reference.Type != target.ResourceType)
            || scope.MembershipTypes.All(type => !Matches(type, target)))
        {
            throw Invalid();
        }
    }

    internal static bool Equivalent(
        ScimProvisioningScope scope,
        string left,
        string right
    ) => ScimMembershipTarget.Resolve(scope, left) == ScimMembershipTarget.Resolve(scope, right);

    internal static ScimResourceTypeDefinition Definition(
        ScimProvisioningScope scope,
        ScimResourceRecord row
    )
    {
        var declarations = scope.MembershipTypes;
        return declarations.FirstOrDefault(type => Matches(type, row)) ?? throw Invalid();
    }

    private static bool Matches(
        ScimResourceTypeDefinition type,
        ScimResourceRecord row
    ) => type.Name == row.ResourceType
        && type.BaseSchema.Id == row.BaseSchemaId
        && type.Endpoint == row.ResourceEndpoint;

    internal static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The membership must identify one valid resource in the authorized inventory.");

    private static string? Text(
        JsonElement member,
        string name
    )
    {
        foreach (var item in member.EnumerateObject())
        {
            if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return item.Value.ValueKind switch
                {
                    JsonValueKind.String => item.Value.GetString(),
                    JsonValueKind.Null => null,
                    JsonValueKind.Undefined
                        or JsonValueKind.Object
                        or JsonValueKind.Array
                        or JsonValueKind.Number
                        or JsonValueKind.True
                        or JsonValueKind.False => throw Invalid(),
                    _ => throw Invalid(),
                };
            }
        }

        return null;
    }
}
