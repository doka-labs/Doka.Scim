using System.Data;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimMembershipMigrationTests
{
    private const string OwnedPrefix = "Owned_";

    [Fact]
    public async Task GetDifferences_HostOwnedConnectionAndScimAdapter_FindsNoMembershipModelDifference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var host = new DbContext(
            new DbContextOptionsBuilder().UseScimSqliteConnection(connection, OwnedPrefix)
                .Options);

        await using var adapter = new DbContext(
            new DbContextOptionsBuilder().UseScimSqlite(connection.ConnectionString, OwnedPrefix)
                .Options);

        var hostModel = DesignModel(host);
        var adapterModel = DesignModel(adapter);

        // Act
        var differences = host
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(adapterModel, hostModel);

        // Assert
        Assert.Empty(differences);
    }

    [Fact]
    public async Task ReachableTo_GroupCreatedThroughHostOwnedConnection_ReturnsTheGroupAsParentOfItsMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var host = new DbContext(
            new DbContextOptionsBuilder().UseScimSqliteConnection(connection, OwnedPrefix)
                .Options);

        var (memberId, groupId) = await CreateGroupWithMemberAsync(host, cancellationToken);
        var keys = await host
            .Set<ScimResourceRecord>()
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        var member = keys[memberId];
        await using var view = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var parents = await host
            .Graph<ScimMembershipGraph>()
            .InGraph(member.InventoryDigest)
            .Structural()
            .ReachableTo(member.StorageKey)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        await view.CommitAsync(cancellationToken);

        // Assert
        var parent = Assert.Single(parents);
        Assert.Equal(keys[groupId].StorageKey, parent);
    }

    private static IRelationalModel DesignModel(
        DbContext context
    ) => context
        .GetService<IDesignTimeModel>()
        .Model
        .GetRelationalModel();

    private static async Task<(string MemberId, string GroupId)> CreateGroupWithMemberAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        var store = new EfScimStore<DbContext>(host, new ScimUserNamePreparation(), TimeProvider.System, []);
        var scope = new ScimProvisioningScope("tenant", "source", "client");
        var user = await store.CreateUserAsync(scope, new ScimUserCreate("member"), cancellationToken);
        var group = ScimIdentityResourceTypes.Group;
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { group.BaseSchema.Id },
                displayName = "team",
                members = new[] { new { value = user.Id } },
            });

        var created = await store.CreateAsync(
            scope,
            group,
            ScimResourceInputValidator.Parse(payload, group),
            cancellationToken);

        return (user.Id, Assert.IsType<string>(
            created
                .Resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false));
    }
}
