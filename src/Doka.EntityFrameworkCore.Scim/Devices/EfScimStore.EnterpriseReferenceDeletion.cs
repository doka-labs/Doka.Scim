namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private async Task StageEnterpriseReferenceDeletionAsync(
        ScimProvisioningScope scope,
        ScimResourceRecord endpoint,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var policy = _devices.ReferenceDeletion;
        if (policy is null)
        {
            return;
        }

        var mode = policy.GetDisposition(scope, endpoint.Id);
        if (mode == ScimEnterpriseReferenceDisposition.Preserve)
        {
            return;
        }

        if (mode is not (ScimEnterpriseReferenceDisposition.Restrict or ScimEnterpriseReferenceDisposition.Clean))
        {
            throw new InvalidOperationException("The configured endpoint reference disposition is invalid.");
        }

        const string schema = ScimDeviceCredentialStore.EnterpriseSchema;
        var references = await (from attr in _context
                    .Set<ScimAttributeRecord>()
                    .AsNoTracking()
                join device in _context
                    .Set<ScimResourceRecord>()
                    .AsNoTracking() on attr.StorageKey equals device.StorageKey
                where attr.ManagerTargetKey == endpoint.StorageKey
                    && device.InventoryDigest == endpoint.InventoryDigest
                    && device.BaseSchemaId == ScimDeviceSchemas.Device.Id
                    && attr.SchemaId == schema
                    && attr.AttributePath == ScimAttributePaths.ApplicationsValue
                select new
                {
                    device.Id,
                    device.ResourceType,
                    attr.TextValue,
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var targets = references
            .Where(row => row.TextValue == endpoint.Id)
            .Select(row => (row.Id, row.ResourceType))
            .Distinct()
            .OrderBy(row => row.Id, StringComparer.Ordinal);

        foreach (var (id, resourceType) in targets)
        {
            if (mode == ScimEnterpriseReferenceDisposition.Restrict)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    null,
                    "The endpoint application has a retained reference.");
            }

            var (grant, type) = AuthorizeReferenceCleanup(policy, scope, endpoint, id, resourceType);
            var current = await RequiredAsync(grant, type, id, null, ScimDeviceAccessMode.Patch, cancellationToken)
                .ConfigureAwait(false);

            var operations = ApplicationRemoval(current.Snapshot.Resource, endpoint, type);
            await StageUpdateAsync(
                    grant,
                    type,
                    id,
                    null,
                    null,
                    "patch",
                    operations,
                    null,
                    session,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static (ScimProvisioningScope Grant, ScimResourceTypeDefinition Type) AuthorizeReferenceCleanup(
        IScimEnterpriseReferenceDeletion policy,
        ScimProvisioningScope scope,
        ScimResourceRecord endpoint,
        string id,
        string resourceType
    )
    {
        const string schema = ScimDeviceCredentialStore.EnterpriseSchema;
        var grant = policy.AuthorizeCleanup(scope, endpoint.Id, id);
        if (grant is null
            || grant.TenantId != scope.TenantId
            || grant.SourceId != scope.SourceId
            || !grant.CanWriteField(schema, ScimAttributeNames.Applications)
            || !grant.CanWriteField(schema, ScimAttributePaths.ApplicationsValue))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The Device reference correction is unauthorized.");
        }

        var type = grant.MembershipTypes.SingleOrDefault(item
                => item.Name == resourceType && item.BaseSchema.Id == ScimDeviceSchemas.Device.Id)
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The referenced Device collection is unavailable for cleanup.");

        // WHY: The corrected Device keeps references to other applications, whose addresses need the service base.
        return grant.ServiceBase is null && scope.ServiceBase is { } serviceBase
            ? (grant.WithServiceBase(serviceBase), type)
            : (grant, type);
    }

    /// <summary>Builds the patch that removes the deleted endpoint application from a Device that keeps another
    /// one.</summary>
    private static ImmutableArray<ScimPatchOperation> ApplicationRemoval(
        JsonElement resource,
        ScimResourceRecord endpoint,
        ScimResourceTypeDefinition type
    )
    {
        const string schema = ScimDeviceCredentialStore.EnterpriseSchema;
        var applications = resource
            .GetProperty(schema)
            .GetProperty(ScimAttributeNames.Applications);

        if (applications
            .EnumerateArray()
            .All(item => item
                    .GetProperty(ScimAttributeNames.Value)
                    .GetString()
                == endpoint.Id))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The Device must retain a valid application assignment.");
        }

        return ScimPatchParser.ParseElement(
            JsonSerializer.SerializeToElement(
                new
                {
                    schemas = new[] { ScimMessageUris.PatchOp },
                    Operations = new[]
                    {
                        new
                        {
                            op = ScimPatchOperations.Remove,
                            path = schema + ":applications[value eq " + JsonSerializer.Serialize(endpoint.Id) + "]",
                        },
                    },
                }),
            type);
    }
}
