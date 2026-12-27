namespace Doka.Scim.Protocol.Importing;

/// <summary>Source-safe report of one source sync run, with no field values and no keys.</summary>
/// <param name="Results">The outcome of every row and of every removed resource, in processing order.</param>
[PublicAPI]
public sealed record ScimSourceSyncReport(ImmutableArray<ScimSourceSyncResult> Results)
{
    /// <summary>
    ///     Gets the id of the run, which every journal entry of the run carries; see
    /// <see cref="ScimFileRunHost.RunId" />.
    /// </summary>
    public string RunId { get; init; } = string.Empty;

    /// <summary>
    ///     Gets whether the planned removals of resources or of one field exceeded their safeguard; a blocked run
    ///     writes nothing.
    /// </summary>
    public bool Blocked { get; init; }

    /// <summary>Gets the number of Users a complete run planned to deactivate or delete.</summary>
    public int PlannedUserRemovals { get; init; }

    /// <summary>Gets the number of Groups a complete run planned to delete.</summary>
    public int PlannedGroupRemovals { get; init; }

    /// <summary>
    ///     Gets whether a complete run kept every unlisted User because a User record had no readable key.
    /// </summary>
    public bool UserRemovalsWithheld { get; init; }

    /// <summary>
    ///     Gets whether a complete run kept every unlisted Group because a Group record had no readable key.
    /// </summary>
    public bool GroupRemovalsWithheld { get; init; }

    /// <summary>
    ///     Gets the fields a complete run of an extra source planned to clear, by kind and field. The counts cover the
    ///     records that lack a field and the resources the file no longer lists.
    /// </summary>
    public ImmutableArray<ScimFieldRemoval> FieldRemovals { get; init; } = [];

    /// <summary>
    ///     Gets the digest of the planned field removals, which a <see cref="ScimFieldRemovalRelease" /> names, or an
    ///     empty string when the run planned none. It covers the tenant, the source, the channel, the resource ids and
    ///     the fields, and no value of the file.
    /// </summary>
    public string PlanDigest { get; init; } = string.Empty;

    /// <inheritdoc />
    public override string ToString() => nameof(ScimSourceSyncReport);
}
