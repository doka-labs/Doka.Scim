namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Observed local transaction outcome for one authorized write attempt.</summary>
[PublicAPI]
public enum ScimTransactionOutcome
{
    /// <summary>No transaction outcome is established.</summary>
    Unknown,

    /// <summary>The transaction owner confirmed commit.</summary>
    Committed,

    /// <summary>The transaction owner confirmed rollback.</summary>
    RolledBack,
}
