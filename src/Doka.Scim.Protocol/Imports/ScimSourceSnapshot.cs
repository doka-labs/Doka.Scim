namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     The records one source delivers in one run, with the number of records per kind its reader could not read.
/// </summary>
/// <param name="Users">The User records.</param>
/// <param name="Groups">The Group records.</param>
[PublicAPI]
public sealed record ScimSourceSnapshot(
    IReadOnlyList<ScimSourceRow> Users,
    IReadOnlyList<ScimSourceRow> Groups
)
{
    /// <summary>Gets the number of User records the reader could not read; their keys are unknown.</summary>
    public int UnreadUsers { get; init; }

    /// <summary>Gets the number of Group records the reader could not read; their keys are unknown.</summary>
    public int UnreadGroups { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimSourceSnapshot);
}
