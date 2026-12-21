namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
/// The net change of one membership save: the group and member pairs that became or stopped being reachable, and the
/// direct edges that were added or removed.
/// </summary>
internal sealed class ScimMembershipTopologyChange
{
    internal List<(string Group, string Member)> Gained { get; } = [];

    internal List<(string Group, string Member)> Lost { get; } = [];

    internal HashSet<(string Group, string Member)> AddedEdges { get; } = [];

    internal HashSet<(string Group, string Member)> RemovedEdges { get; } = [];
}
