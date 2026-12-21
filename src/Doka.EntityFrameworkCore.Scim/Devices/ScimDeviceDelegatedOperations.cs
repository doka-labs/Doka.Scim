namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Read, update and delete rights that may be separately delegated for one device or endpoint application.
/// </summary>
[PublicAPI]
[Flags]
public enum ScimDeviceDelegatedOperations
{
    /// <summary>Revoke the delegation.</summary>
    None = 0,

    /// <summary>Read or find the resource.</summary>
    Read = 1,

    /// <summary>Replace writable attributes.</summary>
    Replace = 2,

    /// <summary>Patch writable attributes.</summary>
    Patch = 4,

    /// <summary>Delete the resource.</summary>
    Delete = 8,
}
