namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     Allows one complete run to clear fields beyond the field safeguard, exactly as a blocked run planned it.
/// </summary>
/// <remarks>
///     The release names one plan by its digest and the fields it allows. A run whose plan differs in the tenant, the
///     source, the channel, a resource or a field has another digest, so the release does not apply and the run is
///     blocked again.
/// </remarks>
[PublicAPI]
public sealed class ScimFieldRemovalRelease
{
    /// <summary>Allows the removals of a plan that somebody reviewed.</summary>
    /// <param name="planDigest">The <see cref="ScimSourceSyncReport.PlanDigest" /> of the blocked run.</param>
    /// <param name="removals">
    ///     The entries of <see cref="ScimSourceSyncReport.FieldRemovals" /> to allow. An exceeded entry left out keeps
    ///     the run blocked.
    /// </param>
    /// <exception cref="ArgumentException">The digest is empty or no removal is named.</exception>
    public ScimFieldRemovalRelease(
        string planDigest,
        IEnumerable<ScimFieldRemoval> removals
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planDigest);
        ArgumentNullException.ThrowIfNull(removals);
        PlanDigest = planDigest;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        Removals = removals.ToImmutableArray();
        if (Removals.IsEmpty)
        {
            throw new ArgumentException("A release names the removals it allows.", nameof(removals));
        }
    }

    /// <summary>Gets the digest of the only plan the release applies to.</summary>
    public string PlanDigest { get; }

    /// <summary>Gets the allowed removals.</summary>
    public ImmutableArray<ScimFieldRemoval> Removals { get; }

    internal bool Allows(
        string planDigest,
        ScimFieldRemoval removal
    ) => string.Equals(planDigest, PlanDigest, StringComparison.Ordinal) && Removals.Contains(removal);
}
