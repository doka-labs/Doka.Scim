namespace Doka.Scim.Protocol.Events;

/// <summary>Specific authorization to issue a first historical Notice after a corrected recipient agreement.</summary>
[PublicAPI]
public sealed record ScimPublicationCorrection(
    string OriginalAgreement,
    string NewAgreement,
    string OriginalTransaction,
    Func<string, bool> AllowsNoticePath,
    bool RequiresManualRelease = false
);
