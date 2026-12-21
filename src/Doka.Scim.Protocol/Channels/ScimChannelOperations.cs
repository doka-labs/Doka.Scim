namespace Doka.Scim.Protocol.Channels;

/// <summary>Operations a configured channel may perform on the tenant inventory.</summary>
[PublicAPI]
[Flags]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimChannelOperations
{
    /// <summary>No operation. A channel declared with no operation stops the start.</summary>
    None = 0,

    /// <summary>Reading single resources and searching.</summary>
    Read = 1,

    /// <summary>Creating resources with POST.</summary>
    Create = 2,

    /// <summary>Replacing resources with PUT.</summary>
    Replace = 4,

    /// <summary>Modifying resources with PATCH.</summary>
    Patch = 8,

    /// <summary>Deleting resources with DELETE.</summary>
    Delete = 16,

    /// <summary>Submitting Bulk requests.</summary>
    Bulk = 32,
}
