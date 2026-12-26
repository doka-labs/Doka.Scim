namespace Doka.Scim.Protocol.Accounts;

/// <summary>
///     How long the provider keeps account data that no longer has an effect. A period that is null keeps the data
///     until an explicit erasure.
/// </summary>
[PublicAPI]
public sealed record ScimAccountRetention
{
    /// <summary>
    ///     Keeps the link of a deleted source User for this period. The link of a detached User that still exists
    ///     carries the detach decision and never expires.
    /// </summary>
    public TimeSpan? EndedLinks
    {
        get;
        init => field = Positive(value, nameof(EndedLinks));
    }

    /// <summary>Keeps the account events, with their actor and operation, for this period.</summary>
    public TimeSpan? Events
    {
        get;
        init => field = Positive(value, nameof(Events));
    }

    /// <summary>
    ///     Keeps the origin of a released profile field for this period. A field with a local override stays until
    ///     the override is cleared.
    /// </summary>
    public TimeSpan? ReleasedProfileFields
    {
        get;
        init => field = Positive(value, nameof(ReleasedProfileFields));
    }

    private static TimeSpan? Positive(
        TimeSpan? value,
        string name
    ) => value is { } period && period <= TimeSpan.Zero
        ? throw new ArgumentOutOfRangeException(name, value, "A retention period is positive.")
        : value;
}
