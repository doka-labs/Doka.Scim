namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Binds the release of additional SET subject identifiers to a resource type, a scope and a recipient.
/// </summary>
internal static class ScimOutboundIdentifiers
{
    /// <summary>
    ///     Narrows the identifiers the policy selects for a subject to unique, readable and valid fields of the
    ///     resource type that the scope and the recipient, when given, may read.
    /// </summary>
    internal static ScimSetEventPolicy? Bind(
        ScimSetEventPolicy? policy,
        ScimResourceTypeDefinition? type,
        ScimProvisioningScope scope,
        (Func<string, bool> AllowsSchema, Func<string, string, bool> AllowsField)? target = null
    )
    {
        if (policy?.SelectOutboundIdentifiers is not { } select)
        {
            return policy;
        }

        return new ScimSetEventPolicy
        {
            MaximumPatchOperations = policy.MaximumPatchOperations,
            PatchPathLimits = policy.PatchPathLimits,
            AdditionalNoticeNames = policy.AdditionalNoticeNames,
            AllowsSubjectIdentifier = policy.AllowsSubjectIdentifier,
            SelectOutboundIdentifiers = uri =>
            {
                var released = new JsonObject();
                if (type is null
                    || select(uri) is not { } candidates)
                {
                    return released;
                }

                foreach (var member in candidates)
                {
                    if (!ScimFilterParser.TryParsePath(member.Key, out var path)
                        || path.ResolveSchema(type) is not { } definition
                        || !type.TryResolveAttribute(definition.Id, path.Attribute, null, out var parent)
                        || !type.TryResolveAttribute(definition.Id, path.Attribute, path.SubAttribute, out var field)
                        || (member.Key is not (ScimAttributeNames.Id or ScimAttributeNames.ExternalId)
                            && field.Uniqueness == ScimUniqueness.None))
                    {
                        throw new InvalidOperationException(
                            "The selected SET subject identifier has no qualifying schema definition.");
                    }

                    var schema = definition.Id;
                    var local = path.SubAttribute is null
                        ? field.Name
                        : parent.Name + "." + field.Name;

                    bool Allows(
                        string key
                    ) => scope.CanReadField(schema, key)
                        && (target is not { } recipient || recipient.AllowsField(schema, key));

                    if (parent.RequiresProtectedStorage
                        || field.RequiresProtectedStorage
                        || (target is { } schemaRecipient && !schemaRecipient.AllowsSchema(schema))
                        || !Allows(parent.Name)
                        || (path.SubAttribute is not null && !Allows(local)))
                    {
                        continue;
                    }

                    if (member.Key is not (ScimAttributeNames.Id or ScimAttributeNames.ExternalId))
                    {
                        var value = JsonSerializer.SerializeToElement(member.Value);
                        var valid = field.MultiValued
                            ? value.ValueKind == JsonValueKind.Array
                            && value.GetArrayLength() > 0
                            && value
                                .EnumerateArray()
                                .All(item => ScimPrimitiveValue.IsValid(field, item))
                            : ScimPrimitiveValue.IsValid(field, value);

                        if (!valid)
                        {
                            throw new InvalidOperationException(
                                "The selected SET subject identifier does not match its SCIM attribute definition.");
                        }
                    }

                    released.Add(member.Key, member.Value?.DeepClone());
                }

                return released;
            },
        };
    }
}
