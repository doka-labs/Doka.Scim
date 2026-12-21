using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines("preview")]
    [DatabaseLines("inspect")]
    [DatabaseLines("pending")]
    public async Task Observation_HostSqlRunDuringAuthorization_IsRolledBack(
        int databaseLevel,
        int efLevel,
        string observation
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var host = new Host { Automatic = true };
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: true), TestCancellationToken)).Id;
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        host.MutateOnAuthorize = true;

        // Act
        await ObserveAsync(admin, observation, user);

        // Assert
        Assert.True(
            (await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).LocalRight);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_OwnedAccountWithALocalRight_Returns409AndKeepsTheUserAndAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var host = new Host { Automatic = true };
        await using var db = Create(database, connection);
        var store = CreateStore(
            db,
            new ScimAccountMapping<Db>(ScimAccountProjectionValues.OwnedDeletion, host, TimeProvider.System));

        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: true), TestCancellationToken)).Id;

        // Act
        var error = await Record.ExceptionAsync(() => store.DeleteAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            user,
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        await using var retry = Create(database, connection);
        var writer = CreateStore(
            retry,
            new ScimAccountMapping<Db>(ScimAccountProjectionValues.OwnedDeletion, host, TimeProvider.System));

        Assert.NotNull(await writer.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken));
        Assert.True((await retry.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_OwnedAccountWithoutALocalRight_DeletesTheAccountWithTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var host = new Host { Automatic = true };
        string user;
        await using (var db = Create(database, connection))
        {
            var store = CreateStore(
                db,
                new ScimAccountMapping<Db>(ScimAccountProjectionValues.OwnedDeletion, host, TimeProvider.System));

            user = (await store.CreateUserAsync(Hr, new ScimUserCreate("one", Active: true), TestCancellationToken)).Id;
        }

        await using var retry = Create(database, connection);
        var writer = CreateStore(
            retry,
            new ScimAccountMapping<Db>(ScimAccountProjectionValues.OwnedDeletion, host, TimeProvider.System));

        var local = await retry.Accounts.SingleAsync(TestCancellationToken);
        local.LocalRight = false;
        await retry.SaveChangesAsync(TestCancellationToken);

        // Act
        await writer.DeleteAsync(Hr, ScimIdentityResourceTypes.User, user, null, TestCancellationToken);

        // Assert
        Assert.Empty(await retry.Accounts.ToListAsync(TestCancellationToken));
        Assert.Null(await writer.GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SetStatus_ScimChangeRejectedByALaterMapping_RollsBackTheSharedDatabaseAccountEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);

        // WHY: The options callback below is kept by the service registration; it binds the method of the database
        // instead of capturing the variable that this method disposes.
        Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var services = new ServiceCollection();
        services.AddSingleton(new Host { Automatic = true });
        services.AddScimSharedAccountProjection<Db, Db, Host>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            (_, open, options) => useHost(options, open));

        await using var provider = services.BuildServiceProvider();
        using var access = provider.CreateScope();
        var mapping = access.ServiceProvider.GetRequiredService<ScimAccountMapping<Db>>();
        await CreateStore(db, mapping)
            .CreateUserAsync(Hr, new ScimUserCreate("one", Active: false), TestCancellationToken);

        RequireOutcome(
            false,
            (await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Effective);

        var failed = new EfScimStore<Db>(
            db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            [mapping, new RejectWrite()],
            [mapping]);

        var user = (await db
            .Set<ScimResourceRecord>()
            .SingleAsync(TestCancellationToken)).Id;

        // Act
        var error = await Record.ExceptionAsync(() => SetStatus(failed, Hr, user, true));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var fresh = Create(database, connection);
        Assert.False((await fresh.Accounts.SingleAsync(TestCancellationToken)).Effective);
        var stored = await CreateStore(fresh)
            .GetAsync(Hr, ScimIdentityResourceTypes.User, user, TestCancellationToken);

        Assert.NotNull(stored);
        Assert.False(
            stored
                .Resource
                .GetProperty("active")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_ActiveUserOfALinkedTenantThroughTheSharedProjection_MakesTheAccountEffective(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);

        // WHY: The options callback below is kept by the service registration; it binds the method of the database
        // instead of capturing the variable that this method disposes.
        Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var services = new ServiceCollection();
        services.AddSingleton(new Host { Automatic = true });
        services.AddScimSharedAccountProjection<Db, Db, Host>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            (_, open, options) => useHost(options, open));

        await using var provider = services.BuildServiceProvider();
        using var access = provider.CreateScope();
        var mapping = access.ServiceProvider.GetRequiredService<ScimAccountMapping<Db>>();

        // Act
        await CreateStore(db, mapping)
            .CreateUserAsync(PartnerHr, new ScimUserCreate("one", Active: true), TestCancellationToken);

        // Assert
        await using var fresh = Create(database, connection);
        Assert.True((await fresh.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    /// <summary>Runs the administration call a data row names; each of them is a read-only observation.</summary>
    private static Task ObserveAsync(
        ScimAccountAdministration<Db> admin,
        string observation,
        string user
    ) => observation switch
    {
        "preview" => admin.PreviewAsync(Hr, "app", Account, TestCancellationToken),
        "inspect" => admin.InspectAsync(Hr, "app", user, TestCancellationToken),
        _ => admin.PendingGenerationAsync(Hr, "app", 8, TestCancellationToken),
    };
}
