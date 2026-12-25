using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_NewAccountWithoutActive_DesiresItInactive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var (store, admin) = DefaultPolicy(
            db,
            new Host
            {
                Automatic = true,
                NewlyCreated = true,
            });

        // Act
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one"), TestCancellationToken)).Id;

        // Assert
        Assert.False(await DesiredAsync(admin, user));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateUserAsync_ExistingAccountWithoutActive_DesiresItsAdministrativeStatus(
        int databaseLevel,
        int efLevel,
        bool administrative
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await db.Accounts.ExecuteUpdateAsync(
            setters => setters.SetProperty(row => row.Administrative, administrative),
            TestCancellationToken);

        var (store, admin) = DefaultPolicy(db, new Host { Automatic = true });

        // Act
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one"), TestCancellationToken)).Id;

        // Assert
        Assert.Equal(administrative, await DesiredAsync(admin, user));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task Replace_LeaderRemovesActive_KeepsTheLastDesiredStatus(
        int databaseLevel,
        int efLevel,
        bool supplied
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var (store, admin) = DefaultPolicy(db, new Host { Automatic = true });
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: supplied), TestCancellationToken))
            .Id;

        // Act
        await SetStatus(store, Hr, user, null);

        // Assert
        Assert.Equal(supplied, await DesiredAsync(admin, user));
        var stored = await store.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken);
        Assert.NotNull(stored);
        Assert.False(stored.Resource.TryGetProperty(ScimAttributeNames.Active, out _));
    }

    /// <summary>Maps the leading source with the policy defaults and no rights.</summary>
    private static (EfScimStore<Db> Store, ScimAccountAdministration<Db> Admin) DefaultPolicy(
        Db db,
        Host host
    )
    {
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        var store = CreateStore(db, mapping);

        return (store, new ScimAccountAdministration<Db>(store, [mapping]));
    }

    private static async Task<bool?> DesiredAsync(
        ScimAccountAdministration<Db> admin,
        string user
    )
    {
        var link = await admin.InspectAsync(Hr, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The user has no account link.");

        return link.DesiredActive;
    }
}
