namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class
    ScimAccountDeletionConcurrentWriteSpecification<TServer> : ScimAccountDeletionSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    protected ScimAccountDeletionConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_OneOfTwoSources_DoesNotAttemptTheOwnershipProof(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var host = new AccountHost();
        await using var db = new AccountsDb(CreateOptions(database));
        await InitializeAsync(db, localGrant: false);
        var (store, _) = Services(db, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, host);
        var first = (await store.CreateUserAsync(Shared.Lead, new ScimUserCreate("idp"), TestCancellationToken)).Id;
        await store.CreateUserAsync(Shared.Csv, new ScimUserCreate("csv"), TestCancellationToken);

        // Act
        await store.DeleteAsync(Shared.Lead, ScimIdentityResourceTypes.User, first, null, TestCancellationToken);

        // Assert
        Assert.Equal(0, host.OwnershipAttempts);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastSourceWhileAnotherApplicationAddsALocalDependency_Throws409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var account = await PrepareLastSourceAsync(database);
        AddDependencyBeforeTheProof(account);

        // Act
        var failure = await Record.ExceptionAsync(() => DeleteLastSourceAsync(account));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastSourceRejectedForANewDependency_KeepsTheUserAndItsAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var account = await PrepareLastSourceAsync(database);
        AddDependencyBeforeTheProof(account);

        // Act
        _ = await Record.ExceptionAsync(() => DeleteLastSourceAsync(account));

        // Assert
        account.Host.BeforeProof = null;
        await using var check = new AccountsDb(account.Options);
        var (store, admin) = Services(check, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, account.Host);
        Assert.NotNull(await store.GetUserAsync(Shared.Csv, account.Last, TestCancellationToken));
        var inspected = await admin.InspectAsync(Shared.Csv, "app", account.Last, TestCancellationToken);
        Assert.NotNull(inspected);
        Assert.False(inspected.Deleted);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastSourceOfAnAccountWithALocalGrant_Throws409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var account = await GrantLocallyAfterTheRejectedDependencyAsync(database);

        // Act
        var failure = await Record.ExceptionAsync(() => DeleteLastSourceAsync(account));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    // WHY: Concurrency contract: the deleting context still tracks the account as provider owned while another writer
    // has released that ownership, and the deletion must follow the committed row, not the stale tracked copy.
    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastSourceAfterAnotherWriterReleasedTheProviderOwnership_Throws409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var account = await GrantLocallyAfterTheRejectedDependencyAsync(database);
        await using var unowned = new AccountsDb(account.Options);
        var tracked = await unowned.Accounts.SingleAsync(TestCancellationToken);
        tracked.LocalGrant = false;
        await unowned.SaveChangesAsync(TestCancellationToken);
        await ReleaseProviderOwnershipAsync(account);
        if (!tracked.ProviderOwned)
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        var (store, _) = Services(unowned, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, account.Host);

        // Act
        var failure = await Record.ExceptionAsync(() => store.DeleteAsync(
            Shared.Csv,
            ScimIdentityResourceTypes.User,
            account.Last,
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastSourceWithExclusiveProviderOwnership_DeletesTheAccountAndTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var account = await RestoreExclusiveOwnershipAfterTheRejectionsAsync(database);
        await using var success = new AccountsDb(account.Options);
        var (writer, _) = Services(success, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, account.Host);

        // Act
        await writer.DeleteAsync(Shared.Csv, ScimIdentityResourceTypes.User, account.Last, null, TestCancellationToken);

        // Assert
        Assert.Empty(
            await success
                .Accounts
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));

        Assert.Null(await writer.GetUserAsync(Shared.Csv, account.Last, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_EveryLastSourceAttempt_ProvesTheOwnershipAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var account = await RestoreExclusiveOwnershipAfterTheRejectionsAsync(database);
        await using var success = new AccountsDb(account.Options);
        var (writer, _) = Services(success, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, account.Host);

        // Act
        await writer.DeleteAsync(Shared.Csv, ScimIdentityResourceTypes.User, account.Last, null, TestCancellationToken);

        // Assert
        Assert.Equal(4, account.Host.OwnershipAttempts);
    }

    /// <summary>Creates the provider-owned account with an IdP and a CSV user and deletes the IdP user.</summary>
    private static async Task<LastSourceAccount> PrepareLastSourceAsync(
        ScimTestDatabase database
    )
    {
        var options = CreateOptions(database);
        var host = new AccountHost();
        await using var db = new AccountsDb(options);
        await InitializeAsync(db, localGrant: false);
        var (store, _) = Services(db, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, host);
        var first = (await store.CreateUserAsync(Shared.Lead, new ScimUserCreate("idp"), TestCancellationToken)).Id;
        var last = (await store.CreateUserAsync(Shared.Csv, new ScimUserCreate("csv"), TestCancellationToken)).Id;
        await store.DeleteAsync(Shared.Lead, ScimIdentityResourceTypes.User, first, null, TestCancellationToken);

        return new LastSourceAccount(options, host, last);
    }

    private static void AddDependencyBeforeTheProof(
        LastSourceAccount account
    ) => account.Host.BeforeProof = async cancellationToken =>
    {
        await using var otherApplicationWriter = new AccountsDb(account.Options);
        otherApplicationWriter.Dependencies.Add(new LocalDependency { AccountId = 1 });
        await otherApplicationWriter.SaveChangesAsync(cancellationToken);
    };

    private static void RequireRejection(
        Exception? error
    )
    {
        if (error is not ScimProtocolException)
        {
            throw new InvalidOperationException("The arranged deletion was not rejected.");
        }
    }

    private static async Task DeleteLastSourceAsync(
        LastSourceAccount account
    )
    {
        await using var attempt = new AccountsDb(account.Options);
        var (store, _) = Services(attempt, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, account.Host);
        await store.DeleteAsync(Shared.Csv, ScimIdentityResourceTypes.User, account.Last, null, TestCancellationToken);
    }

    /// <summary>
    /// Lets a new dependency reject the deletion, then removes the dependency and grants the account locally.
    /// </summary>
    private static async Task<LastSourceAccount> GrantLocallyAfterTheRejectedDependencyAsync(
        ScimTestDatabase database
    )
    {
        var account = await PrepareLastSourceAsync(database);
        AddDependencyBeforeTheProof(account);
        RequireRejection(await Record.ExceptionAsync(() => DeleteLastSourceAsync(account)));
        account.Host.BeforeProof = null;
        await using var check = new AccountsDb(account.Options);
        check.Remove(await check.Dependencies.SingleAsync(TestCancellationToken));
        var stored = await check.Accounts.SingleAsync(TestCancellationToken);
        stored.LocalGrant = true;
        await check.SaveChangesAsync(TestCancellationToken);

        return account;
    }

    private static async Task ReleaseProviderOwnershipAsync(
        LastSourceAccount account
    )
    {
        await using var independentOwner = new AccountsDb(account.Options);
        (await independentOwner.Accounts.SingleAsync(TestCancellationToken)).ProviderOwned = false;
        await independentOwner.SaveChangesAsync(TestCancellationToken);
    }

    /// <summary>
    /// Runs every rejected deletion of the last source (new dependency, local grant, released ownership) and then
    /// restores exclusive provider ownership.
    /// </summary>
    private static async Task<LastSourceAccount> RestoreExclusiveOwnershipAfterTheRejectionsAsync(
        ScimTestDatabase database
    )
    {
        var account = await GrantLocallyAfterTheRejectedDependencyAsync(database);
        RequireRejection(await Record.ExceptionAsync(() => DeleteLastSourceAsync(account)));
        await using (var unowned = new AccountsDb(account.Options))
        {
            var tracked = await unowned.Accounts.SingleAsync(TestCancellationToken);
            tracked.LocalGrant = false;
            await unowned.SaveChangesAsync(TestCancellationToken);
            await ReleaseProviderOwnershipAsync(account);
            var (store, _) = Services(unowned, ScimAccountDeletionConcurrentWriteValues.LastSourcePolicy, account.Host);
            Assert.IsType<ScimProtocolException>(
                await Record.ExceptionAsync(() => store.DeleteAsync(
                    Shared.Csv,
                    ScimIdentityResourceTypes.User,
                    account.Last,
                    null,
                    TestCancellationToken)));
        }

        await using var owner = new AccountsDb(account.Options);
        (await owner.Accounts.SingleAsync(TestCancellationToken)).ProviderOwned = true;
        await owner.SaveChangesAsync(TestCancellationToken);

        return account;
    }

    private sealed record LastSourceAccount(
        DbContextOptions<AccountsDb> Options,
        AccountHost Host,
        string Last
    );
}

// WHY: A file-local type is visible only in its own file, so the case names the two scopes of the base specification
// here again.
file static class Shared
{
    internal static readonly ScimProvisioningScope Lead = new("tenant", "idp", "admin");

    internal static readonly ScimProvisioningScope Csv = new("partner", "csv", "admin");
}
