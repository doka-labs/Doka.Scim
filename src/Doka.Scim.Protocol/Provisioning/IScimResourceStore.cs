namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Source-scoped operations for identity resources.</summary>
/// <remarks>
/// The returned identity requires read access to id, meta, meta.resourceType, meta.created,
/// meta.lastModified and meta.version. Inaccessible profile fields are returned as null.
/// A create that cannot return its required fields fails atomically. A read hides an
/// inaccessible identity unless the scope explicitly permits disclosure of an object denial.
/// The compact methods use the source's registered User or Group definition when present.
/// Bind the mounted catalog to the scope when using custom collection routes locally.
/// Other named resource types can be addressed explicitly through IScimResourceService.
/// </remarks>
[PublicAPI]
public interface IScimResourceStore
{
    /// <summary>Commits a user and its required mapping effects.</summary>
    Task<ScimStoredResource> CreateUserAsync(
        ScimProvisioningScope scope,
        ScimUserCreate request,
        CancellationToken cancellationToken
    );

    /// <summary>Commits a group and its required mapping effects.</summary>
    Task<ScimStoredResource> CreateGroupAsync(
        ScimProvisioningScope scope,
        ScimGroupCreate request,
        CancellationToken cancellationToken
    );

    /// <summary>Reads a user from the authorized source inventory.</summary>
    Task<ScimStoredResource?> GetUserAsync(
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken
    );

    /// <summary>Reads a group from the authorized source inventory.</summary>
    Task<ScimStoredResource?> GetGroupAsync(
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken
    );
}
