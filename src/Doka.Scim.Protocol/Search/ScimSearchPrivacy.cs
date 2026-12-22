namespace Doka.Scim.Protocol.Search;

internal static class ScimSearchPrivacy
{
    internal static bool ContainsSensitiveValue(
        ScimFilter filter,
        ScimResourceTypeDefinition type,
        ScimSearchGrant grant,
        ScimCompatibilityProfile profile
    )
    {
        foreach (var (atom, path) in ScimSearchComparisonPaths.Enumerate(filter))
        {
            if (ScimDeviceSchemas.TryGetPairingSchema(type, path.Schema, out _, out var pairing)
                && pairing.TryGetAttribute(path.Attribute, out var credential)
                && (credential.RequiresProtectedStorage
                    || grant.RestrictsUriFilter?.Invoke(
                        new ScimFilterPath(pairing.Id, credential.Name, null),
                        atom.Literal)
                    == true))
            {
                return true;
            }

            if (type.TryResolveAttribute(path.Schema, path.Attribute, null, out var root)
                && type.TryResolveAttribute(path.Schema, path.Attribute, path.SubAttribute, out var field)
                && (root.RequiresProtectedStorage
                    || field.RequiresProtectedStorage
                    || HostRestricts(grant, type, path, root, field, atom.Literal)
                    || (atom.ImplicitValue(field) is { } value
                        && (value.RequiresProtectedStorage
                            || HostRestricts(
                                grant,
                                type,
                                path with { SubAttribute = value.Name },
                                root,
                                value,
                                atom.Literal)))
                    || (Personal(type, root, field, atom) && !ClientLookup(profile, root, field, atom))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HostRestricts(
        ScimSearchGrant grant,
        ScimResourceTypeDefinition type,
        ScimFilterPath path,
        ScimAttributeDefinition root,
        ScimAttributeDefinition field,
        JsonElement literal
    )
    {
        if (grant.RestrictsUriFilter is not { } restricts)
        {
            return false;
        }

        var child = path.SubAttribute is null
            ? null
            : field.Name;

        var schema = path.ResolveSchema(type);
        if (schema == type.BaseSchema)
        {
            return restricts(new ScimFilterPath(null, root.Name, child), literal)
                || restricts(new ScimFilterPath(type.BaseSchema.Id, root.Name, child), literal);
        }

        return schema is not null && restricts(new ScimFilterPath(schema.Id, root.Name, child), literal);
    }

    // WHY: Entra and Okta document a GET with the email address of the user as their lookup before a creation. The
    // refusal RFC 7644 section 7.5.2 recommends would stop their provisioning, so a channel of their profile may send
    // this one comparison in the URI.
    // https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5.2
    // https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/
    // https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups
    private static bool ClientLookup(
        ScimCompatibilityProfile profile,
        ScimAttributeDefinition root,
        ScimAttributeDefinition field,
        ScimAttributeFilter atom
    ) => profile is ScimCompatibilityProfile.Entra or ScimCompatibilityProfile.Okta
        && atom.Operation == ScimFilterOperator.Equal
        && (root.Name == ScimAttributeNames.UserName
            || (root.Name == ScimAttributeNames.Emails
                && (field == root || field.Name == ScimAttributeNames.Value)));

    private static bool Personal(
        ScimResourceTypeDefinition type,
        ScimAttributeDefinition root,
        ScimAttributeDefinition field,
        ScimAttributeFilter atom
    )
    {
        if (type.BaseSchema.Id != ScimIdentitySchemas.User.Id
            || !type.BaseSchema.TryGetAttribute(root.Name, out var actual)
            || actual != root)
        {
            return false;
        }

        return root.Name switch
        {
            ScimAttributeNames.Name or ScimAttributeNames.Addresses => field.Name is not (ScimAttributeNames.Type
                or ScimAttributeNames.Primary),
            ScimAttributeNames.Emails or ScimAttributeNames.PhoneNumbers or ScimAttributeNames.Ims => field == root
                || field.Name is ScimAttributeNames.Value or ScimAttributeNames.Display,
            ScimAttributeNames.UserName => atom.Literal.ValueKind == JsonValueKind.String
                && atom
                    .Literal
                    .GetRequiredString()
                    .Contains('@', StringComparison.Ordinal),
            _ => false,
        };
    }
}
