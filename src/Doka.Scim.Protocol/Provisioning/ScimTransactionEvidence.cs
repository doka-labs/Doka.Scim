namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Receives the actual storage result independently of a later HTTP error or disconnect.</summary>
[PublicAPI]
public sealed class ScimTransactionEvidence
{
    private int _outcome;

    /// <summary>Gets the latest observation of the transaction owner.</summary>
    public ScimTransactionOutcome Outcome => (ScimTransactionOutcome)Volatile.Read(ref _outcome);

    /// <summary>
    ///     Gets whether the latest attempt changed the resource, or null when the store does not say so.
    /// </summary>
    /// <remarks>
    ///     WHY: A channel's version does not move for a field it cannot read, so only the store knows whether a write
    ///     of such a field changed anything.
    /// </remarks>
    internal bool? Changed { get; private set; }

    /// <summary>Forgets the change of an earlier write that shares this evidence.</summary>
    internal void BeginWrite() => Changed = null;

    /// <summary>Records whether the attempt found anything to change.</summary>
    internal void ObserveChange(
        bool changed
    ) => Changed = changed;

    /// <summary>Records only what the store confirmed for this attempt.</summary>
    public void Observe(
        ScimTransactionOutcome outcome
    )
    {
        // WHY: A repeated attempt starts without an outcome, and its stage decides again whether anything changes.
        if (outcome == ScimTransactionOutcome.Unknown)
        {
            BeginWrite();
        }

        Volatile.Write(ref _outcome, (int)outcome);
    }
}
