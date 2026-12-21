namespace Doka.Scim.Protocol.Channels;

/// <summary>One configured channel with its compiled field tables.</summary>
internal sealed record ScimChannelEntry(
    ScimChannel Channel,
    ScimChannelPolicy Policy
)
{
    /// <summary>Gets the tenant of the channel, with the default tenant for a channel that names none.</summary>
    internal string TenantId => Channel.TenantId ?? ScimChannelRegistry.DefaultTenant;

    /// <summary>Checks whether the channel lists the operation.</summary>
    internal bool Allows(
        ScimChannelOperations operation
    ) => (Channel.Operations & operation) == operation;

    /// <summary>Maps a provisioning operation to the channel operation that permits it.</summary>
    internal static ScimChannelOperations For(
        ScimProvisioningOperation operation
    ) => operation switch
    {
        ScimProvisioningOperation.Read or ScimProvisioningOperation.Search => ScimChannelOperations.Read,
        ScimProvisioningOperation.Create => ScimChannelOperations.Create,
        ScimProvisioningOperation.Replace => ScimChannelOperations.Replace,
        ScimProvisioningOperation.Patch => ScimChannelOperations.Patch,
        ScimProvisioningOperation.Delete => ScimChannelOperations.Delete,
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null),
    };

    /// <summary>Refuses an operation the channel does not list with 403.</summary>
    internal void Demand(
        ScimChannelOperations operation
    )
    {
        if (!Allows(operation))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The channel does not allow this operation.");
        }
    }
}
