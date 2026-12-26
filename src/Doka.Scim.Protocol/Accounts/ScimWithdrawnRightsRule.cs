namespace Doka.Scim.Protocol.Accounts;

/// <summary>What an approved generation does with rights whose group mapping it removes or narrows.</summary>
[PublicAPI]
public enum ScimWithdrawnRightsRule
{
    /// <summary>The generation withdraws the rights.</summary>
    Withdraw = 0,

    /// <summary>
    ///     Contributions granted by an earlier generation stay under provider management while the User remains a
    ///     member of the group and the link is live. New members receive nothing.
    /// </summary>
    Keep = 1,

    /// <summary>
    ///     The generation withdraws the provider share and hands the rights to the ownership adapter of the host.
    /// </summary>
    Transfer = 2,
}
