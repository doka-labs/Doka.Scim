using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ActivateAsync_TargetBindingDenied_RollsBackWithoutAnAccountEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var seed = Create(database, connection);
        var denied = await DeniedBinding.ArrangeAsync(seed, firstActivation: true);
        await using var db = Create(database, connection);

        // Act
        var error = await Record.ExceptionAsync(() => denied.ActivateAsync(db));

        // Assert
        Assert.IsType<UnauthorizedAccessException>(error);
        Assert.Null(denied.Host.Last);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAsync_RetryAfterADeniedBinding_LinksTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var seed = Create(database, connection);
        var denied = await DeniedBinding.ArrangeAsync(seed, firstActivation: true);
        await using (var rejected = Create(database, connection))
        {
            await RequireFailureAsync<UnauthorizedAccessException>(() => denied.ActivateAsync(rejected));
        }

        denied.Host.DenyTargetBinding = false;
        await using var db = Create(database, connection);

        // Act
        await denied.ActivateAsync(db);

        // Assert
        await AssertLinkedAsync(seed, denied);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingUnboundGenerationAsync_UserWrittenUnderThePriorGeneration_NamesThatGeneration(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var seed = Create(database, connection);
        var denied = await DeniedBinding.ArrangeAsync(seed, firstActivation: false);
        var admin = new ScimAccountAdministration<Db>(CreateStore(seed, denied.Next), [denied.Next]);

        // Act
        var pending = await admin.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.Single(pending)
                .PriorGeneration);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_TargetBindingDenied_RollsBackWithoutAnAccountEffect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var seed = Create(database, connection);
        var denied = await DeniedBinding.ArrangeAsync(seed, firstActivation: false);
        await using var db = Create(database, connection);

        // Act
        var error = await Record.ExceptionAsync(() => denied.ReconcileUnboundAsync(db));

        // Assert
        Assert.IsType<UnauthorizedAccessException>(error);
        Assert.Null(denied.Host.Last);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_RetryAfterADeniedBinding_LinksTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var seed = Create(database, connection);
        var denied = await DeniedBinding.ArrangeAsync(seed, firstActivation: false);
        await using (var rejected = Create(database, connection))
        {
            await RequireFailureAsync<UnauthorizedAccessException>(() => denied.ReconcileUnboundAsync(rejected));
        }

        denied.Host.DenyTargetBinding = false;
        await using var db = Create(database, connection);

        // Act
        await denied.ReconcileUnboundAsync(db);

        // Assert
        await AssertLinkedAsync(seed, denied);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_RestartBetweenBatches_DrainsEveryUnmatchedLinkWithOneResolution(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var priorDb = Create(database, connection);
        var drain = await UnboundDrain.ArrangeAsync(priorDb);
        await using var restarted = Create(database, connection);
        var continuation = new ScimAccountAdministration<Db>(CreateStore(restarted, drain.Next), [drain.Next]);

        // Act
        // WHY: The drain is a state sequence: one batch runs before the restart and the remaining batch after it,
        // and together they must reconcile every unmatched link once.
        await using (var first = Create(database, connection))
        {
            var admin = new ScimAccountAdministration<Db>(CreateStore(first, drain.Next), [drain.Next]);
            var batch = await admin.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken);
            await admin.ReconcileUnboundAsync(Hr, batch.Single(), TestCancellationToken);
        }

        var remaining = await continuation.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken);
        await continuation.ReconcileUnboundAsync(Hr, remaining.Single(), TestCancellationToken);

        // Assert
        Assert.Single(remaining);
        Assert.Empty(await continuation.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken));
        Assert.Equal(drain.Calls + 1, drain.Host.Resolutions);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_ExplicitlyDetachedLinkAfterTheRestart_StaysDetachedWithoutAnAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var priorDb = Create(database, connection);
        var drain = await UnboundDrain.ArrangeAsync(priorDb);
        await using var restarted = Create(database, connection);
        var continuation = await drain.DrainAsync(database, connection, restarted);

        // Act
        var detached = await continuation.InspectAsync(Hr, "app", drain.One, TestCancellationToken);

        // Assert
        Assert.NotNull(detached);
        Assert.True(detached.Detached);
        Assert.Null(detached.Account);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetStatus_ExplicitlyDetachedUserAfterTheRestart_ResolvesNoAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var priorDb = Create(database, connection);
        var drain = await UnboundDrain.ArrangeAsync(priorDb);
        await using var restarted = Create(database, connection);
        await drain.DrainAsync(database, connection, restarted);
        drain.Host.Automatic = true;

        // Act
        await SetStatus(CreateStore(restarted, drain.Next), Hr, drain.One, true);

        // Assert
        Assert.Equal(drain.Calls + 1, drain.Host.Resolutions);
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_ExplicitlyDetachedUserAtItsCurrentRevision_LinksTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var priorDb = Create(database, connection);
        var drain = await UnboundDrain.ArrangeAsync(priorDb);
        await using var restarted = Create(database, connection);
        var continuation = await drain.DrainAsync(database, connection, restarted);
        var detached = await continuation.InspectAsync(Hr, "app", drain.One, TestCancellationToken)
            ?? throw new InvalidOperationException("The detached link is missing.");

        drain.Host.Automatic = true;
        await SetStatus(CreateStore(restarted, drain.Next), Hr, drain.One, true);

        // Act
        await continuation.LinkAsync(Hr, "app", drain.One, Account, detached.Revision, TestCancellationToken);

        // Assert
        var link = await continuation.InspectAsync(Hr, "app", drain.One, TestCancellationToken);
        Assert.NotNull(link);
        Assert.Equal(Account, link.Account);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_UserReconciledAfterTheRestart_MarksItsLinkDeleted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var priorDb = Create(database, connection);
        var drain = await UnboundDrain.ArrangeAsync(priorDb);
        await using var restarted = Create(database, connection);
        var continuation = await drain.DrainAsync(database, connection, restarted);

        // Act
        await CreateStore(restarted, drain.Next)
            .DeleteAsync(Hr, ScimIdentityResourceTypes.User, drain.Two, null, TestCancellationToken);

        // Assert
        var link = await continuation.InspectAsync(Hr, "app", drain.Two, TestCancellationToken);
        Assert.NotNull(link);
        Assert.True(link.Deleted);
    }

    private static async Task RequireFailureAsync<TException>(
        Func<Task> step
    )
        where TException : Exception
    {
        if (await Record.ExceptionAsync(step) is not TException)
        {
            throw new InvalidOperationException("The arranged step did not fail as expected.");
        }
    }

    private static async Task AssertLinkedAsync(
        Db seed,
        DeniedBinding denied
    )
    {
        var read = new ScimAccountAdministration<Db>(CreateStore(seed, denied.Next), [denied.Next]);
        var link = await read.InspectAsync(Hr, "app", denied.User, TestCancellationToken);
        Assert.NotNull(link);
        Assert.Equal(Account, link.Account);
    }

    /// <summary>
    /// A user whose automatic link the host refuses to bind; it was written either before any account mapping, so
    /// it waits for a first activation, or under the first generation, so it waits for the unbound reconciliation.
    /// </summary>
    private sealed class DeniedBinding
    {
        private DeniedBinding(
            Host host,
            ScimAccountMapping<Db> next,
            string user
        )
        {
            Host = host;
            Next = next;
            User = user;
        }

        internal Host Host { get; }

        internal ScimAccountMapping<Db> Next { get; }

        internal string User { get; }

        internal static async Task<DeniedBinding> ArrangeAsync(
            Db seed,
            bool firstActivation
        )
        {
            var host = new Host();
            var store = CreateStore(seed);
            if (!firstActivation)
            {
                store = CreateStore(
                    seed,
                    new ScimAccountMapping<Db>(
                        new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
                        host,
                        TimeProvider.System));
            }

            var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("source"), TestCancellationToken)).Id;
            var next = new ScimAccountMapping<Db>(
                new ScimAccountPolicy("tenant", "app", 2, "hr", []) { LinkedTenants = ["partner"] },
                host,
                TimeProvider.System);

            host.Automatic = true;
            host.DenyTargetBinding = true;

            return new DeniedBinding(host, next, user);
        }

        internal async Task ActivateAsync(
            Db db
        )
        {
            var admin = new ScimAccountAdministration<Db>(CreateStore(db, Next), [Next]);
            var item = (await admin.PendingActivationAsync(Hr, "app", 1, TestCancellationToken)).Single();
            await admin.ActivateAsync(Hr, item, TestCancellationToken);
        }

        internal async Task ReconcileUnboundAsync(
            Db db
        )
        {
            var admin = new ScimAccountAdministration<Db>(CreateStore(db, Next), [Next]);
            var item = (await admin.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken)).Single();
            await admin.ReconcileUnboundAsync(Hr, item, TestCancellationToken);
        }
    }

    /// <summary>
    /// Two users of the first generation, the first of them explicitly detached, and the second generation that
    /// drains their unmatched links.
    /// </summary>
    private sealed class UnboundDrain
    {
        private UnboundDrain(
            Host host,
            ScimAccountMapping<Db> next,
            string one,
            string two,
            int calls
        )
        {
            Host = host;
            Next = next;
            One = one;
            Two = two;
            Calls = calls;
        }

        internal Host Host { get; }

        internal ScimAccountMapping<Db> Next { get; }

        internal string One { get; }

        internal string Two { get; }

        internal int Calls { get; }

        internal static async Task<UnboundDrain> ArrangeAsync(
            Db priorDb
        )
        {
            var host = new Host();
            var old = new ScimAccountMapping<Db>(
                new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
                host,
                TimeProvider.System);

            var initial = CreateStore(priorDb, old);
            var one = (await initial.CreateUserAsync(Hr, new ScimUserCreate("one"), TestCancellationToken)).Id;
            var two = (await initial.CreateUserAsync(Hr, new ScimUserCreate("two"), TestCancellationToken)).Id;
            await new ScimAccountAdministration<Db>(initial, [old]).DetachAsync(
                Hr,
                "app",
                one,
                0,
                TestCancellationToken);

            var next = new ScimAccountMapping<Db>(
                new ScimAccountPolicy("tenant", "app", 2, "hr", []) { LinkedTenants = ["partner"] },
                host,
                TimeProvider.System);

            return new UnboundDrain(host, next, one, two, host.Resolutions);
        }

        /// <summary>
        /// Reconciles one batch, restarts and reconciles the rest; returns the restarted administration.
        /// </summary>
        internal async Task<ScimAccountAdministration<Db>> DrainAsync(
            ScimTestDatabase database,
            DbConnection connection,
            Db restarted
        )
        {
            await using (var first = Create(database, connection))
            {
                var admin = new ScimAccountAdministration<Db>(CreateStore(first, Next), [Next]);
                var batch = await admin.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken);
                await admin.ReconcileUnboundAsync(Hr, batch.Single(), TestCancellationToken);
            }

            var continuation = new ScimAccountAdministration<Db>(CreateStore(restarted, Next), [Next]);
            var remaining = await continuation.PendingUnboundGenerationAsync(Hr, "app", 1, TestCancellationToken);
            await continuation.ReconcileUnboundAsync(Hr, remaining.Single(), TestCancellationToken);

            return continuation;
        }
    }
}
