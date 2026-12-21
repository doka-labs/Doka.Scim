namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimProvisioningFields
{
    internal static ScimResourceInput ParseInput(
        ReadOnlyMemory<byte> bytes,
        ScimResourceTypeDefinition type,
        int maximumJsonDepth,
        ScimProvisioningAccess access,
        bool creating
    ) => ScimResourceInputValidator.Parse(
        bytes,
        type,
        maximumJsonDepth,
        (schema, path) => ScimSubmittedFields.Demand(access.Scope, schema, path),

        // WHY: Microsoft asks SCIM applications not to transform data received from Entra ID, so an Entra
        // connection keeps email values as sent; every other connection receives the RFC 7643 canonical form.
        // https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups
        canonicalValues: access.CompatibilityProfile != ScimCompatibilityProfile.Entra,

        // WHY: Okta sends a password in every create request, also without password sync, as a placeholder whose
        // value is not relevant; an Okta connection therefore does not store it. Okta syncs real passwords with a
        // later PATCH, which this leaves untouched.
        // https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/
        ignoreCreationPassword: creating && access.CompatibilityProfile == ScimCompatibilityProfile.Okta);

    internal static HashSet<string> CheckInput(
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        ScimResourceInput input
    )
    {
        var supplied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in input.WritableAttributes.EnumerateObject())
        {
            if (member.NameEquals(ScimAttributeNames.Schemas))
            {
                continue;
            }

            var extension = type.Extensions.FirstOrDefault(e => e.Schema.Id == member.Name);
            if (extension is null)
            {
                if (type.TryResolveAttribute(null, member.Name, null, out var field))
                {
                    ScimSubmittedFields.Visit(
                        access.Scope,
                        type.BaseSchema.Id,
                        field,
                        field.Name,
                        member.Value,
                        supplied,
                        access.Capabilities?.ChangePassword != false);
                }
            }
            else
            {
                VisitExtension(access, extension, member.Value, supplied);
            }
        }

        VisitWriteOnly(access, type, input, supplied);

        return supplied;
    }

    private static void VisitExtension(
        ScimProvisioningAccess access,
        ScimSchemaExtension extension,
        JsonElement value,
        HashSet<string> supplied
    )
    {
        foreach (var item in value.EnumerateObject())
        {
            if (ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, item.Name, out var pairing))
            {
                foreach (var paired in item.Value.EnumerateObject())
                {
                    if (pairing.TryGetAttribute(paired.Name, out var pairedField))
                    {
                        ScimSubmittedFields.Visit(
                            access.Scope,
                            pairing.Id,
                            pairedField,
                            pairedField.Name,
                            paired.Value,
                            supplied,
                            access.Capabilities?.ChangePassword != false);
                    }
                }
            }
            else if (extension.Schema.TryGetAttribute(item.Name, out var field))
            {
                ScimSubmittedFields.Visit(
                    access.Scope,
                    extension.Schema.Id,
                    field,
                    field.Name,
                    item.Value,
                    supplied,
                    access.Capabilities?.ChangePassword != false);
            }
        }
    }

    private static void VisitWriteOnly(
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        HashSet<string> supplied
    )
    {
        var writeOnlyValues = input.GetWriteOnlyValues();

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < writeOnlyValues.Length; i++)
        {
            var secret = writeOnlyValues[i];
            var segments = secret
                .Path
                .Split('/')
                .Skip(1)
                .Select(part => part
                    .Replace("~1", "/", StringComparison.Ordinal)
                    .Replace("~0", "~", StringComparison.Ordinal))
                .ToArray();

            var extension = type.Extensions.FirstOrDefault(e => e.Schema.Id == segments[0]);
            var schema = extension?.Schema.Id ?? type.BaseSchema.Id;
            var fields = segments
                .Skip(
                    extension is null
                        ? 0
                        : 1)
                .Where(part => !part.All(char.IsAsciiDigit))
                .ToArray();

            if (!type.TryResolveAttribute(schema, fields[0], null, out var field))
            {
                throw Denied();
            }

            var path = field.Name;
            for (var index = 1; index < fields.Length; index++)
            {
                ScimSubmittedFields.Demand(access.Scope, schema, path);
                if (!field.TryGetSubAttribute(fields[index], out var child))
                {
                    throw Denied();
                }

                field = child;
                path += "." + field.Name;
            }

            ScimSubmittedFields.Visit(
                access.Scope,
                schema,
                field,
                path,
                secret.GetValue(),
                supplied,
                access.Capabilities?.ChangePassword != false);
        }
    }

    internal static HashSet<string> CheckPatch(
        ScimProvisioningAccess access,
        ImmutableArray<ScimPatchOperation> operations
    )
    {
        var supplied = new HashSet<string>(StringComparer.Ordinal);
        ScimSubmittedFields.CheckPatch(
            access.Scope,
            operations,
            supplied,
            access.Capabilities?.ChangePassword != false);

        return supplied;
    }

    private static ScimProtocolException Denied() => new(
        ScimHttpStatusCodes.Forbidden,
        null,
        "Attribute access denied.");
}
