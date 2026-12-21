namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipPatchSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const int ChainLength = 32;

    protected ScimMembershipPatchSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_UserAtTheEndOfADeepChain_ListsTheFirstGroupDirectAndEveryAncestorIndirect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var chain = await ArrangeDeepChainAsync(lab, cancellationToken);
        await using var reader = lab.NewContext();

        // Act
        var groups = await ReadAffiliationsAsync(
            CreateStore(reader),
            ScimMembershipPatchValues.Directory,
            chain.User,
            cancellationToken);

        // Assert
        Assert.Equal(ChainLength + 2, groups.Count);
        Assert.Equal("direct", groups[chain.Groups[0]]);
        Assert.All(chain.Groups.Skip(1), id => Assert.Equal("indirect", groups[id]));
        Assert.Equal("direct", groups[chain.Alternate]);
        Assert.Equal("indirect", groups[chain.Root]);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_MiddleGroupOfADeepChain_KeepsOnlyTheStillReachableAncestors(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var chain = await ArrangeDeepChainAsync(lab, cancellationToken);
        Dictionary<string, string?> before;
        await using (var reader = lab.NewContext())
        {
            before = await ReadAffiliationsAsync(
                CreateStore(reader),
                ScimMembershipPatchValues.Directory,
                chain.User,
                cancellationToken);
        }

        const int cut = ChainLength / 2;

        // Act
        await lab.Store.DeleteAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            chain.Groups[cut],
            null,
            cancellationToken);

        // Assert
        await using var check = lab.NewContext();
        var after = await ReadAffiliationsAsync(
            CreateStore(check),
            ScimMembershipPatchValues.Directory,
            chain.User,
            cancellationToken);

        Assert.Equal(cut + 2, after.Count);
        Assert.All(chain.Groups.Take(cut), id => Assert.Equal(before[id], after[id]));
        Assert.Equal("direct", after[chain.Alternate]);
        Assert.Equal("indirect", after[chain.Root]);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SubgroupReplacedByItsAncestor_UpdatesBothUsersAcrossTheNewCycle(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var store = lab.Store;
        var first = await CreateUserAsync(store, ScimMembershipPatchValues.Directory, "first", cancellationToken);
        var second = await CreateUserAsync(store, ScimMembershipPatchValues.Directory, "second", cancellationToken);
        var former = await GroupAsync(store, ScimMembershipPatchValues.Directory, "former", [first], cancellationToken);
        var group = await GroupAsync(store, ScimMembershipPatchValues.Directory, "group", [former], cancellationToken);
        var ancestor = await GroupAsync(
            store,
            ScimMembershipPatchValues.Directory,
            "ancestor",
            [group, second],
            cancellationToken);

        var patch = Patch($$"""[{"op":"replace","path":"members","value":[{"value":"{{ancestor}}"}]}]""");

        // Act
        await store.PatchAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            group,
            patch,
            null,
            cancellationToken);

        // Assert
        await using var reader = lab.NewContext();
        var committed = CreateStore(reader);
        var firstUser = await committed.GetAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Users,
            first,
            cancellationToken);

        var remaining = Assert.Single(
            Assert
                .IsType<ScimResourceSnapshot>(firstUser)
                .Resource
                .GetProperty("groups")
                .EnumerateArray());

        Assert.Equal(
            former,
            remaining
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "direct",
            remaining
                .GetProperty("type")
                .GetString());

        var affiliations = await ReadAffiliationsAsync(
            committed,
            ScimMembershipPatchValues.Directory,
            second,
            cancellationToken);

        Assert.Equal(2, affiliations.Count);
        Assert.Equal("direct", affiliations[ancestor]);
        Assert.Equal("indirect", affiliations[group]);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_InvalidMemberTypeBeforeAMissingPath_ReturnsInvalidValueWithoutAChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var store = lab.Store;
        var group = await store.CreateGroupAsync(
            ScimMembershipPatchValues.Directory,
            new ScimGroupCreate("group"),
            cancellationToken);

        var target = await store.CreateGroupAsync(
            ScimMembershipPatchValues.Directory,
            new ScimGroupCreate("nested"),
            cancellationToken);

        var changes = await lab
            .Db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        var operations = Patch(
            $$"""
            [{"op":"add","path":"members","value":[{"value":"{{target.Id}}","type":"User"}]},
             {"op":"remove","path":"members[value eq \"missing\"]"}]
            """);

        // Act
        var error = await Record.ExceptionAsync(() => store.PatchAsync(
            ScimMembershipPatchValues.Directory,
            ScimMembershipPatchValues.Groups,
            group.Id,
            operations,
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Equal(
            changes,
            await lab
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.False(
            await lab
                .Db
                .Set<ScimGroupMemberRecord>()
                .AnyAsync(cancellationToken));

        Assert.Equal(
            group,
            await store.GetGroupAsync(ScimMembershipPatchValues.Directory, group.Id, cancellationToken));
    }

    private static async Task<DeepChain> ArrangeDeepChainAsync(
        MembershipLab lab,
        CancellationToken cancellationToken
    )
    {
        var store = lab.Store;
        var user = await CreateUserAsync(store, ScimMembershipPatchValues.Directory, "member", cancellationToken);
        var chain = new string[ChainLength];
        var child = user;
        for (var index = 0; index < chain.Length; index++)
        {
            child = await GroupAsync(
                store,
                ScimMembershipPatchValues.Directory,
                FormattableString.Invariant($"group-{index}"),
                [child],
                cancellationToken);

            chain[index] = child;
            lab.Db.ChangeTracker.Clear();
        }

        var alternate = await GroupAsync(
            store,
            ScimMembershipPatchValues.Directory,
            "alternate",
            [user],
            cancellationToken);

        var root = await GroupAsync(
            store,
            ScimMembershipPatchValues.Directory,
            "root",
            [chain[^1], alternate],
            cancellationToken);

        return new DeepChain(user, chain, alternate, root);
    }

    /// <summary>A user nested through a chain of groups, an alternate direct group and a root over both.</summary>
    private sealed record DeepChain(
        string User,
        string[] Groups,
        string Alternate,
        string Root
    );
}
