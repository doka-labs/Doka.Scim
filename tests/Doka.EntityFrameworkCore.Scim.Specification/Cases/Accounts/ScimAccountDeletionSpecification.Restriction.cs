using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountDeletionSpecification<TServer>
{
    private const string OwnershipConflict =
        "The host could not establish exclusive ownership and safe account deletion.";

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastLinkWithARestrictingDependentRow_Returns409OwnershipConflict(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var lastLink = await LastLink.ArrangeAsync(
            database,
            new AccountHost { TrustsForeignKey = true },
            dependent: true);

        // Act
        var error = await lastLink.DeleteAsync();

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((409, null, OwnershipConflict), (rejected.Status, rejected.ScimType, rejected.Message));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastLinkWithARestrictingDependentRow_StoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var lastLink = await LastLink.ArrangeAsync(
            database,
            new AccountHost { TrustsForeignKey = true },
            dependent: true);

        // Act
        await lastLink.DeleteAsync();

        // Assert
        await AssertUntouchedAsync(lastLink);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastLinkWithoutARestrictingRowWhenTheHostTrustsTheForeignKey_DeletesUserAndAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var lastLink = await LastLink.ArrangeAsync(
            database,
            new AccountHost { TrustsForeignKey = true },
            dependent: false);

        // Act
        var error = await lastLink.DeleteAsync();

        // Assert
        Assert.Null(error);
        await using var check = new AccountsDb(lastLink.Options);
        var (current, _) = Services(check, lastLink.Policy, lastLink.Host);
        Assert.Null(await current.GetUserAsync(ScimAccountDeletionValues.CsvScope, lastLink.Id, TestCancellationToken));
        Assert.Empty(
            await check
                .Accounts
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastLinkRefusedForAnotherDatabaseReason_ThrowsTheDatabaseFailure(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var lastLink = await LastLink.ArrangeAsync(database, RowWithoutAccountHost(), dependent: false);

        // Act
        var error = await lastLink.DeleteAsync();

        // Assert
        Assert.NotNull(error);
        Assert.IsNotType<ScimProtocolException>(error);
        Assert.IsType<DbException>(error.GetBaseException(), exactMatch: false);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastLinkRefusedForAnotherDatabaseReason_StoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var lastLink = await LastLink.ArrangeAsync(database, RowWithoutAccountHost(), dependent: false);

        // Act
        await lastLink.DeleteAsync();

        // Assert
        await AssertUntouchedAsync(lastLink);
    }

    private static AccountHost RowWithoutAccountHost() => new()
    {
        TrustsForeignKey = true,
        StagesRowWithoutAccount = true,
    };

    /// <summary>Creates the two linked users, removes the leading one and returns the last remaining link.</summary>
    private static async Task<string> ArrangeLastLinkAsync(
        DbContextOptions<AccountsDb> options,
        ScimAccountPolicy policy,
        AccountHost host
    )
    {
        await using var db = new AccountsDb(options);
        await InitializeAsync(db, localGrant: false);
        var (store, _) = Services(db, policy, host);
        var first = (await store.CreateUserAsync(
            ScimAccountDeletionValues.LeadScope,
            new ScimUserCreate("idp"),
            TestCancellationToken)).Id;

        var last = (await store.CreateUserAsync(
            ScimAccountDeletionValues.CsvScope,
            new ScimUserCreate("csv"),
            TestCancellationToken)).Id;

        await store.DeleteAsync(
            ScimAccountDeletionValues.LeadScope,
            ScimIdentityResourceTypes.User,
            first,
            null,
            TestCancellationToken);

        return last;
    }

    private static async Task AssertUntouchedAsync(
        LastLink lastLink
    )
    {
        await using var check = new AccountsDb(lastLink.Options);
        var (store, admin) = Services(check, lastLink.Policy, lastLink.Host);
        Assert.NotNull(
            await store.GetUserAsync(ScimAccountDeletionValues.CsvScope, lastLink.Id, TestCancellationToken));

        var inspection = await admin.InspectAsync(
            ScimAccountDeletionValues.CsvScope,
            "app",
            lastLink.Id,
            TestCancellationToken);

        Assert.NotNull(inspection);
        Assert.False(inspection.Deleted);
        Assert.Single(
            await check
                .Accounts
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));
    }

    /// <summary>
    /// Two linked users of which the leading one is removed, so deleting the remaining link deletes the owned
    /// account; optionally a local row depends on that account.
    /// </summary>
    private sealed class LastLink
    {
        private LastLink(
            DbContextOptions<AccountsDb> options,
            ScimAccountPolicy policy,
            AccountHost host,
            string id
        )
        {
            Options = options;
            Policy = policy;
            Host = host;
            Id = id;
        }

        internal DbContextOptions<AccountsDb> Options { get; }

        internal ScimAccountPolicy Policy { get; }

        internal AccountHost Host { get; }

        internal string Id { get; }

        internal static async Task<LastLink> ArrangeAsync(
            ScimTestDatabase database,
            AccountHost host,
            bool dependent
        )
        {
            var options = CreateOptions(database);
            var policy = new ScimAccountPolicy("tenant", "app", 1, "idp", [])
            {
                LinkedTenants = ["partner"],
                DeleteOwnedAccountOnLastSource = true,
            };

            var last = await ArrangeLastLinkAsync(options, policy, host);
            if (dependent)
            {
                await using var db = new AccountsDb(options);
                db.Dependencies.Add(new LocalDependency { AccountId = 1 });
                await db.SaveChangesAsync(TestCancellationToken);
            }

            return new LastLink(options, policy, host, last);
        }

        internal async Task<Exception?> DeleteAsync()
        {
            await using var attempt = new AccountsDb(Options);
            var (store, _) = Services(attempt, Policy, Host);

            return await Record.ExceptionAsync(() => store.DeleteAsync(
                ScimAccountDeletionValues.CsvScope,
                ScimIdentityResourceTypes.User,
                Id,
                null,
                TestCancellationToken));
        }
    }
}
