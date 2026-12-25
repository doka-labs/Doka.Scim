namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Receives the actual storage result independently of a later HTTP error or disconnect.</summary>
[PublicAPI]
public sealed class ScimTransactionEvidence
{
    private int _outcome;

    /// <summary>Gets the latest observation of the transaction owner.</summary>
    public ScimTransactionOutcome Outcome => (ScimTransactionOutcome)Volatile.Read(ref _outcome);

    /// <summary>Gets whether the confirmed attempt left the resource as it was.</summary>
    internal bool Unchanged { get; private set; }

    /// <summary>Records that the attempt found nothing to change.</summary>
    internal void ObserveUnchanged() => Unchanged = true;

    /// <summary>Records only what the store confirmed for this attempt.</summary>
    public void Observe(
        ScimTransactionOutcome outcome
    )
    {
        // WHY: A repeated attempt starts without an outcome, and its stage decides again whether anything changes.
        if (outcome == ScimTransactionOutcome.Unknown)
        {
            Unchanged = false;
        }

        Volatile.Write(ref _outcome, (int)outcome);
    }
}
