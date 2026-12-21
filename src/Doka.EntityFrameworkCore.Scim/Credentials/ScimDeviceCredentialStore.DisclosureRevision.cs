namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore : IScimRepresentationDisclosure
{
    private const string DefaultTokenRule = "rfc9944-client-token-default-v1";

    /// <inheritdoc />
    public bool CanReleaseNativeCredential(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string schemaId,
        string attribute
    )
    {
        ArgumentNullException.ThrowIfNull(resourceId);
        ArgumentNullException.ThrowIfNull(schemaId);
        ArgumentNullException.ThrowIfNull(attribute);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);

        return ScimNativeCredentialFields.IsNative(type, schemaId, attribute)
            && (schemaId == ScimDeviceSchemas.EndpointApp.Id || scope.CanReadSchema(BluetoothSchema))
            && scope.CanReadField(schemaId, attribute)
            && MayDisclose(scope, resourceId, schemaId, attribute);
    }

    /// <inheritdoc />
    public string? GetRevision(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        var device = ReturnedFields(type)
                .Length
            != 0
                ? _disclosure
                : null;

        var custom = HasCustomFields(type)
            ? _customDisclosure
            : null;

        // WHY: Without a registered policy the EndpointApp clientToken is released by its field grant alone, so that
        // fixed rule is the revision a completion channel binds.
        var defaultRule = device is null && type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id;
        if (device is null
            && custom is null
            && !defaultRule)
        {
            return null;
        }

        static string? Read(
            IScimDisclosurePolicyRevision? policy,
            ScimProvisioningScope scope
        )
        {
            if (policy is null)
            {
                return null;
            }

            var stamp = policy.GetRevision(scope);

            return !string.IsNullOrWhiteSpace(stamp)
                ? stamp
                : throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The current disclosure policy cannot be verified.");
        }

        return Convert.ToHexStringLower(
            SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(
                    new[]
                    {
                        scope.ActorId,
                        defaultRule
                            ? DefaultTokenRule
                            : Read(device, scope),
                        Read(custom, scope),
                    })));
    }

    /// <summary>Applies the registered disclosure policy to a stored credential.</summary>
    /// <remarks>
    ///     WHY: RFC 9944 section 6.2 returns clientToken by default, so without a registered policy the field grant
    ///     alone decides for it. The BLE pairing credentials define no such default and stay withheld.
    ///     https://www.rfc-editor.org/rfc/rfc9944#section-6.2
    /// </remarks>
    private bool MayDisclose(
        ScimProvisioningScope scope,
        string resourceId,
        string schemaId,
        string attribute
    ) => _disclosure?.CanRead(scope, resourceId, schemaId, attribute)
        ?? (schemaId == ScimDeviceSchemas.EndpointApp.Id && attribute == ScimAttributeNames.ClientToken);

    internal bool CanReadProtectedSelector(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        string schema,
        string path
    ) => ScimNativeCredentialFields.IsNative(type, schema, path)
        ? CanReleaseNativeCredential(scope, type, id, schema, path)
        : _customDisclosure?.CanRead(scope, id, schema, path) == true;
}
