using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipPatchSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GroupsWithoutNestedGroups_ReadNoPriorMembershipProjection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var user = await CreateUserAsync(lab.Store, ScimMembershipPatchValues.Directory, "member", cancellationToken);
        lab.Observer.Reads.Clear();

        // Act
        await GroupAsync(lab.Store, ScimMembershipPatchValues.Directory, "left", [user], cancellationToken);
        await GroupAsync(lab.Store, ScimMembershipPatchValues.Directory, "right", [user], cancellationToken);
        await GroupAsync(lab.Store, ScimMembershipPatchValues.Directory, "root", [], cancellationToken);

        // Assert
        Assert.Equal(0, lab.PriorProjectionReads());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_NestedGroupsAdded_ReadsAndTracksNoPriorAffiliations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var paths = await ArrangeTwoPathsAsync(lab, cancellationToken);
        await using var writer = lab.NewContext();
        var priorAffiliations = 0;
        writer.ChangeTracker.Tracked += (_, entry) =>
        {
            if (entry is { FromQuery: true, Entry.Entity: ScimGroupAffiliationRecord })
            {
                priorAffiliations++;
            }
        };

        lab.Observer.Reads.Clear();

        // Act
        await CreateStore(writer)
            .PatchAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Groups,
                paths.Root,
                NestBothPaths(paths),
                null,
                cancellationToken);

        // Assert
        Assert.Equal((0, 0), (lab.PriorProjectionReads(), priorAffiliations));
    }

    [Theory]
    [DatabaseLines("[]")]
    [DatabaseLines("null")]
    public async Task PatchAsync_EmptyMemberAddition_ChangesNothing(
        int databaseLevel,
        int efLevel,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var paths = await ArrangeNestedPathsAsync(lab, cancellationToken);
        var before =
            await lab.Store.GetAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Groups,
                paths.Root,
                cancellationToken)
            ?? throw new InvalidOperationException("The arranged root group is missing.");

        var journalCount = await lab
            .Db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        var edges = await lab
            .Db
            .Set<ScimGroupMemberRecord>()
            .CountAsync(cancellationToken);

        // Act
        await lab.Store.PatchAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            paths.Root,
            Patch($$"""[{"op":"add","path":"members","value":{{value}}}]"""),
            null,
            cancellationToken);

        // Assert
        var preserved = await lab.Store.GetAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            paths.Root,
            cancellationToken);

        Assert.NotNull(preserved);
        Assert.Equal(before.Revision, preserved.Revision);
        Assert.True(JsonElement.DeepEquals(before.Resource, preserved.Resource));
        Assert.Equal(
            edges,
            await lab
                .Db
                .Set<ScimGroupMemberRecord>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            journalCount,
            await lab
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_OneOfTwoMemberEdgesRemoved_KeepsTheIndirectGroupThroughTheOtherPath(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var paths = await ArrangeNestedPathsAsync(lab, cancellationToken);

        // Act
        await RemoveMemberAsync(lab, paths.Left, paths.User, cancellationToken);

        // Assert
        var affiliations = await ReadAffiliationsAsync(
            lab.Store,
            ScimMembershipPatchValues.Directory,
            paths.User,
            cancellationToken);

        Assert.Equal(2, affiliations.Count);
        Assert.Equal("direct", affiliations[paths.Right]);
        Assert.Equal("indirect", affiliations[paths.Root]);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LastMemberEdgeRemoved_DropsEveryGroupOfTheUserAndKeepsTheNesting(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var paths = await ArrangeNestedPathsAsync(lab, cancellationToken);
        await RemoveMemberAsync(lab, paths.Left, paths.User, cancellationToken);

        // Act
        await RemoveMemberAsync(lab, paths.Right, paths.User, cancellationToken);

        // Assert
        var final = await lab.Store.GetAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Users,
            paths.User,
            cancellationToken);

        Assert.NotNull(final);
        Assert.False(final.Resource.TryGetProperty("groups", out _));
        var parent = await lab.Store.GetAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            paths.Root,
            cancellationToken);

        Assert.NotNull(parent);
        Assert.Equal(
            new[] { paths.Left, paths.Right }.Order(StringComparer.Ordinal),
            parent
                .Resource
                .GetProperty("members")
                .EnumerateArray()
                .Select(item => item
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_IndirectMemberPromoted_KeepsTheDirectAncestorAndUnrelatedMemberships(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var store = lab.Store;
        var user = await CreateUserAsync(store, ScimMembershipPatchValues.Directory, "member", cancellationToken);
        var leaf = await GroupAsync(store, ScimMembershipPatchValues.Directory, "leaf", [user], cancellationToken);
        var child = await GroupAsync(store, ScimMembershipPatchValues.Directory, "child", [leaf], cancellationToken);
        var root = await GroupAsync(
            store,
            ScimMembershipPatchValues.Directory,
            "root",
            [child, user],
            cancellationToken);

        var side = await GroupAsync(store, ScimMembershipPatchValues.Directory, "side", [user], cancellationToken);
        var before =
            await store.GetAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Users,
                user,
                cancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        RequireOutcome(
            "indirect",
            (await ReadAffiliationsAsync(store, ScimMembershipPatchValues.Directory, user, cancellationToken))[child]);

        await using var writer = lab.NewContext();
        var trackedAffiliations = 0;
        writer.ChangeTracker.Tracked += (_, entry) =>
        {
            if (entry.Entry.Entity is ScimGroupAffiliationRecord)
            {
                trackedAffiliations++;
            }
        };

        // Act
        await CreateStore(writer)
            .PatchAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Groups,
                child,
                Patch($$"""[{"op":"add","path":"members","value":[{"value":"{{user}}"}]}]"""),
                null,
                cancellationToken);

        // Assert
        Assert.Equal(1, trackedAffiliations);
        await using var reader = lab.NewContext();
        var current = await CreateStore(reader)
            .GetAsync(ScimMembershipPatchValues.Directory, ScimMembershipPatchValues.Users, user, cancellationToken);

        Assert.NotNull(current);
        Assert.Equal(before.Revision + 1, current.Revision);
        var memberships = current
            .Resource
            .GetProperty("groups")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            new[] { leaf, child, root, side }.Order(StringComparer.Ordinal),
            memberships
                .Select(item => item
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal));

        Assert.All(
            memberships,
            item => Assert.Equal(
                "direct",
                item
                    .GetProperty("type")
                    .GetString()));

        var journal = reader.Set<ScimJournalEntry>();
        var change = await journal.SingleAsync(
            row => row.ResourceId == user && row.Revision == current.Revision,
            cancellationToken);

        Assert.Equal(
            new[] { child, user }.Order(StringComparer.Ordinal),
            (await journal
                .Where(row => row.OperationId == change.OperationId)
                .Select(row => row.ResourceId)
                .ToArrayAsync(cancellationToken)).Order(StringComparer.Ordinal));
    }

    private static ImmutableArray<ScimPatchOperation> NestBothPaths(
        MemberPaths paths
    ) => Patch(
        $$"""
        [{"op":"add","path":"members","value":[{"value":"{{paths.Left}}"},{"value":"{{paths.Right}}"}]}]
        """);

    private static Task<ScimResourceSnapshot> RemoveMemberAsync(
        MembershipLab lab,
        string group,
        string user,
        CancellationToken cancellationToken
    ) => lab.Store.PatchAsync(
        ScimMembershipPatchValues.Directory,
        ScimMembershipPatchValues.Groups,
        group,
        Patch($$"""[{"op":"remove","path":"members[value eq \"{{user}}\"]"}]"""),
        null,
        cancellationToken);

    private static async Task<MemberPaths> ArrangeTwoPathsAsync(
        MembershipLab lab,
        CancellationToken cancellationToken
    )
    {
        var user = await CreateUserAsync(lab.Store, ScimMembershipPatchValues.Directory, "member", cancellationToken);
        var left = await GroupAsync(lab.Store, ScimMembershipPatchValues.Directory, "left", [user], cancellationToken);
        var right = await GroupAsync(
            lab.Store,
            ScimMembershipPatchValues.Directory,
            "right",
            [user],
            cancellationToken);

        var root = await GroupAsync(lab.Store, ScimMembershipPatchValues.Directory, "root", [], cancellationToken);

        return new MemberPaths(user, left, right, root);
    }

    /// <summary>Arranges the two paths and nests both groups in the root group.</summary>
    private static async Task<MemberPaths> ArrangeNestedPathsAsync(
        MembershipLab lab,
        CancellationToken cancellationToken
    )
    {
        var paths = await ArrangeTwoPathsAsync(lab, cancellationToken);
        await using var writer = lab.NewContext();
        await CreateStore(writer)
            .PatchAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Groups,
                paths.Root,
                NestBothPaths(paths),
                null,
                cancellationToken);

        return paths;
    }

    /// <summary>A user in two groups, left and right, and a root group that will hold both.</summary>
    private sealed record MemberPaths(
        string User,
        string Left,
        string Right,
        string Root
    );
}
