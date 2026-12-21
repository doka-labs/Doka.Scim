namespace Doka.Scim.Protocol.Search;

/// <summary>Evidence for a qualified cursor count inside the active search snapshot.</summary>
[PublicAPI]
public sealed class ScimSearchTotal
{
    private ScimSearchTotal(
        long? value,
        string evidenceId
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceId);
        if (value is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        Value = value;
        EvidenceId = evidenceId;
    }

    /// <summary>Known nonnegative estimate, or null when the scoped result cannot be estimated.</summary>
    public long? Value { get; }

    /// <summary>
    ///     Trusted host evidence identifier. Kept internal to the operation, never emitted in ListResponse.
    /// </summary>
    public string EvidenceId { get; }

    /// <summary>Provides a qualified estimate applicable to this entire authorized query.</summary>
    public static ScimSearchTotal Estimated(
        long value,
        string evidenceId
    ) => new(value, evidenceId);

    /// <summary>Declares that the current filtered, authorized result was demonstrated to be non-estimable.</summary>
    public static ScimSearchTotal NotEstimable(
        string evidenceId
    ) => new(null, evidenceId);
}
