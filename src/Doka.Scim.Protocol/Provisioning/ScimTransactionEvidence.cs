namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Receives the actual storage result independently of a later HTTP error or disconnect.</summary>
[PublicAPI]
public sealed class ScimTransactionEvidence
{
    private int _outcome;

    /// <summary>Gets the latest observation of the transaction owner.</summary>
    public ScimTransactionOutcome Outcome => (ScimTransactionOutcome)Volatile.Read(ref _outcome);

    /// <summary>Records only what the store confirmed for this attempt.</summary>
    public void Observe(
        ScimTransactionOutcome outcome
    ) => Volatile.Write(ref _outcome, (int)outcome);
}
