using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Membership writes that run at the same time: in separate inventories, on one group, on one user, against a
/// deletion, on the branches of a diamond, and next to a bulk cycle.
/// </summary>
public abstract partial class ScimConcurrentMembershipSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimConcurrentMembershipSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_CycleNextToAnIndependentAdd_LinksTheUserDirectlyAndIndirectly(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await ScimConcurrentCycleLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var membership = await lab.ReadMembershipAsync();
        Assert.Equal(3, membership.Count);
        Assert.Equal("direct", membership[lab.First]);
        Assert.Equal("indirect", membership[lab.Second]);
        Assert.Equal("direct", membership[lab.Independent]);
    }

    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_CycleNextToAnIndependentAdd_StoresOneStructuralPathPerMembership(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await ScimConcurrentCycleLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var membership = await lab.ReadMembershipAsync();
        Assert.Equal(
            membership.ToDictionary(entry => entry.Key, entry => entry.Value == "direct", StringComparer.Ordinal),
            await lab.ReadPathsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_CycleNextToAnIndependentAdd_JournalsEveryUserRevisionInSequence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await ScimConcurrentCycleLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var subject = await lab.ReadUserAsync();
        var revisions = (await lab.ReadJournalAsync())
            .Where(row => row.ResourceId == lab.User)
            .OrderBy(row => row.Revision)
            .Select(row => row.Revision)
            .ToArray();

        Assert.Equal(
            Enumerable
                .Range(1, (int)subject.Revision)
                .Select(revision => (long)revision)
                .ToArray(),
            revisions);
    }

    [Theory]
    [DatabaseLines]
    public async Task RaceAsync_CycleNextToAnIndependentAdd_JournalsAUserRevisionInEachOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var lab = await ScimConcurrentCycleLab.StartAsync(host.AdapterOptions, cancellationToken);

        // Act
        await lab.RaceAsync();

        // Assert
        var journal = await lab.ReadJournalAsync();
        var userOperations = journal
            .Where(row => row.ResourceId == lab.User)
            .Select(row => row.OperationId)
            .ToArray();

        var patch = Assert.Single(journal, row => row.ResourceId == lab.Independent && row.Operation == "patch");
        Assert.Single(userOperations, operation => operation == patch.OperationId);
        Assert.All(
            new[] { lab.First, lab.Second },
            id => Assert.Contains(
                Assert.Single(journal, row => row.ResourceId == id && row.Operation == "create")
                    .OperationId,
                userOperations));
    }

    private static EfScimStore<DbContext> Store(
        DbContext db
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static ImmutableArray<ScimPatchOperation> AddMember(
        string member
    ) => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":"""
            + """[{"op":"add","path":"members","value":[{"value":"""
            + JsonSerializer.Serialize(member)
            + "}]}]}"),
        ScimIdentityResourceTypes.Group);

    private static DbContextOptions Overlapping(
        DbContextOptions options
    ) => new DbContextOptionsBuilder(options).AddInterceptors(new ScimConcurrentStarts())
        .Options;
}
