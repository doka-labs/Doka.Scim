namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Resource access requested by an identity endpoint.</summary>
[PublicAPI]
public enum ScimProvisioningOperation
{
    /// <summary>Read a resource.</summary>
    Read,

    /// <summary>Create a resource.</summary>
    Create,

    /// <summary>Search an authorized set of objects.</summary>
    Search,

    /// <summary>Replace writable fields.</summary>
    Replace,

    /// <summary>Modify selected fields.</summary>
    Patch,

    /// <summary>Remove an authorized resource.</summary>
    Delete,
}
