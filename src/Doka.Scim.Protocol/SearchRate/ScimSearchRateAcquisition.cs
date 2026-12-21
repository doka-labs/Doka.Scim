namespace Doka.Scim.Protocol.Search;

/// <summary>Selects which budgets a search consumes and how their acquisition is committed.</summary>
[PublicAPI]
public enum ScimSearchRateAcquisition
{
    /// <summary>Charge client and installation together, or neither.</summary>
    Atomic,

    /// <summary>Charge the client first and retain its debit if the installation budget denies.</summary>
    ClientFirst,

    /// <summary>Charge the installation first and retain its debit if the client budget denies.</summary>
    InstallationFirst,

    /// <summary>Only the installation quota applies.</summary>
    InstallationOnly,

    /// <summary>Only the scoped client quota applies.</summary>
    ClientOnly,
}
