namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Confirmed owned withdrawal, traced to a durable backend receipt for this exact obligation.</summary>
[PublicAPI]
public sealed record ScimDeviceWithdrawalProof(
    ScimDeviceWithdrawal Withdrawal,
    Guid EvidenceId
);
