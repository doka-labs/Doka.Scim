using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipPatchSpecification<TServer>
{
    private const int TeamSize = 129;

    // WHY: Every member read is awaited, and moving an await into a helper would add a state machine per step, so
    // the case stays above the 100-line guideline.
    [Theory]
    [DatabaseLines("externalId", false, "group", "first second", "before")]
    [DatabaseLines("externalId", true, "group", "second first", "before")]
    [DatabaseLines("displayName", false, "group first second", "first second", "after")]
    [DatabaseLines("displayName", true, "group first second", "second first", "after")]
    public async Task PatchAsync_GroupMetadataChanged_ReconcilesDirectEdgesOnlyWhenMembersAreReordered(
        int databaseLevel,
        int efLevel,
        string path,
        bool reorder,
        string recipients,
        string order,
        string display
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var store = lab.Store;
        var first = await CreateUserAsync(store, ScimMembershipPatchValues.Directory, "first", cancellationToken);
        var second = await CreateUserAsync(store, ScimMembershipPatchValues.Directory, "second", cancellationToken);
        var group = await GroupAsync(
            store,
            ScimMembershipPatchValues.Directory,
            "before",
            [first, second],
            cancellationToken);

        var ids = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["group"] = group,
            ["first"] = first,
            ["second"] = second,
        };

        var patch = MetadataPatch(path, reorder, first, second);
        lab.Observer.Reads.Clear();

        // Act
        await store.PatchAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            group,
            patch,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(
            reorder,
            lab.Observer.Reads.Any(sql => sql.Contains(
                "SCIM direct membership reconciliation",
                StringComparison.Ordinal)));

        lab.Db.ChangeTracker.Clear();
        var savedGroup = Assert.IsType<ScimResourceSnapshot>(
            await store.GetAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Groups,
                group,
                cancellationToken));

        Assert.Equal(
            "after",
            savedGroup
                .Resource
                .GetProperty(path)
                .GetString());

        var journal = lab.Db.Set<ScimJournalEntry>();
        var change = await journal.SingleAsync(
            row => row.ResourceId == group && row.Revision == savedGroup.Revision,
            cancellationToken);

        var journaled = await journal
            .Where(row => row.OperationId == change.OperationId)
            .Select(row => row.ResourceId)
            .ToArrayAsync(cancellationToken);

        Assert.Equal(
            Roles(ids, recipients)
                .Order(StringComparer.Ordinal),
            journaled.Order(StringComparer.Ordinal));

        var expectedOrder = Roles(ids, order);
        Assert.Equal(
            expectedOrder,
            savedGroup
                .Resource
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString()));

        foreach (var user in expectedOrder)
        {
            var saved = await store.GetAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Users,
                user,
                cancellationToken);

            var affiliation = Assert.Single(
                Assert
                    .IsType<ScimResourceSnapshot>(saved)
                    .Resource
                    .GetProperty("groups")
                    .EnumerateArray());

            Assert.Equal(
                group,
                affiliation
                    .GetProperty("value")
                    .GetString());

            Assert.Equal(
                display,
                affiliation
                    .GetProperty("display")
                    .GetString());
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_NestedGroupRemoved_BatchesThePriorAffiliationsAndKeepsEveryDirectMembership(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var users = new string[TeamSize];
        for (var index = 0; index < users.Length; index++)
        {
            users[index] = await CreateUserAsync(
                lab.Store,
                ScimMembershipPatchValues.Directory,
                FormattableString.Invariant($"member-{index}"),
                cancellationToken);
        }

        var team = await GroupAsync(lab.Store, ScimMembershipPatchValues.Directory, "team", users, cancellationToken);
        var root = await GroupAsync(lab.Store, ScimMembershipPatchValues.Directory, "root", [team], cancellationToken);
        RequireOutcome(
            2 * users.Length + 1,
            await lab
                .Db
                .Set<ScimGroupAffiliationRecord>()
                .CountAsync(cancellationToken));

        await using var writer = lab.NewContext();
        var trackedFromQuery = 0;
        writer.ChangeTracker.Tracked += (_, entry) =>
        {
            if (entry is { FromQuery: true, Entry.Entity: ScimGroupAffiliationRecord })
            {
                trackedFromQuery++;
            }
        };

        lab.Observer.Reads.Clear();

        // Act
        await CreateStore(writer)
            .PatchAsync(
                ScimMembershipPatchValues.Directory,
                ScimMembershipPatchValues.Groups,
                root,
                Patch("""[{"op":"remove","path":"members"}]"""),
                null,
                cancellationToken);

        // Assert
        Assert.Equal(2, lab.PriorProjectionReads());
        Assert.Equal(0, trackedFromQuery);
        await using var verification = lab.NewContext();
        var remaining = await verification
            .Set<ScimGroupAffiliationRecord>()
            .AsNoTracking()
            .Select(row => new
            {
                row.GroupKey,
                row.MemberKey,
                row.Direct,
            })
            .ToListAsync(cancellationToken);

        var teamKey = ScimIdentityReservation.KeyFor(
            ScimMembershipPatchValues.Directory.TenantId,
            ScimMembershipPatchValues.Directory.SourceId,
            team);

        Assert.All(
            remaining,
            row =>
            {
                Assert.True(row.Direct);
                Assert.Equal(teamKey, row.GroupKey);
            });

        Assert.Equal(
            users
                .Select(id => ScimIdentityReservation.KeyFor(
                    ScimMembershipPatchValues.Directory.TenantId,
                    ScimMembershipPatchValues.Directory.SourceId,
                    id))
                .Order(StringComparer.Ordinal),
            remaining
                .Select(row => row.MemberKey)
                .Order(StringComparer.Ordinal));
    }

    /// <summary>Resolves a space separated list of roles from a data row to the arranged ids.</summary>
    private static string[] Roles(
        Dictionary<string, string> ids,
        string roles
    ) => roles
        .Split(' ')
        .Select(role => ids[role])

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Sets the metadata field to "after" and, when asked, reverses the two members.</summary>
    private static ImmutableArray<ScimPatchOperation> MetadataPatch(
        string path,
        bool reorder,
        string first,
        string second
    )
    {
        var operations = new List<object>
        {
            new
            {
                op = "replace",
                path,
                value = "after",
            },
        };

        if (reorder)
        {
            operations.Add(
                new
                {
                    op = "replace",
                    path = "members",
                    value = new[] { new { value = second }, new { value = first } },
                });
        }

        return Patch(JsonSerializer.Serialize(operations));
    }
}
