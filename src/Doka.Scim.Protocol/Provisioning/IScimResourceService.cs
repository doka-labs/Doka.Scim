namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Common authoritative resource pipeline for protocol, local and import operations.</summary>
/// <remarks>The returned JSON and write guards expose the scope's readable schemas, fields and relationships.
/// A local snapshot includes authorized request-returnable fields for subsequent representation selection.
/// Revision is the store concurrency token. The projected meta.version field is independently authorized.</remarks>
[PublicAPI]
public interface IScimResourceService
{
    /// <summary>Creates a new resource and commits all required effects.</summary>
    Task<ScimResourceSnapshot> CreateAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        CancellationToken cancellationToken
    );

    /// <summary>Reads one committed resource in the specified tenant and source.</summary>
    Task<ScimResourceSnapshot?> GetAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    );

    /// <summary>Replaces writable resource attributes subject to the supplied version guard.</summary>
    Task<ScimResourceSnapshot> ReplaceAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimResourceInput input,
        ScimWriteGuard? guard,
        CancellationToken cancellationToken
    );

    /// <summary>Applies an ordered PATCH document atomically.</summary>
    Task<ScimResourceSnapshot> PatchAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ImmutableArray<ScimPatchOperation> operations,
        ScimWriteGuard? guard,
        CancellationToken cancellationToken
    );

    /// <summary>Removes the resource while preserving its permanent identity reservation.</summary>
    Task DeleteAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimWriteGuard? guard,
        CancellationToken cancellationToken
    );
}
