using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A file run after an interruption: a repeated record whose confirmation was lost, and a host that starts again
/// without the channel that wrote the resources.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RecordRepeatedAfterALostConfirmation_KeepsOneUserOneAccountAndOneDelivery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lost = new ScimTransientCommitFailure(ScimTransientCommitFailure.ProvisioningWrite) { AfterCommit = true };
        await using var lab = await ScimFileLab.StartAsync(
            database,
            cancellationToken,
            lost,
            configureServices: AddTargets);

        var file = Snapshot([User(1, "1001", "anna")]);
        var interruption = await Record.ExceptionAsync(() => RunAsync(
            lab,
            file,
            ScimSourceSyncMode.Complete,
            cancellationToken));

        var committed = await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken);
        lost.Armed = false;

        // Act
        var report = await RunAsync(lab, file, ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        Assert.NotNull(interruption);
        Assert.Equal(1, lost.Commits);
        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged)], Rows(report));
        Assert.Equal(
            Assert.Single(committed)
                .ResourceId,
            Id(report, 1));

        Assert.Equal(committed, await ReadAsync(lab, ScimIdentityResourceTypes.User, cancellationToken));
        await using var scope = lab.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        Assert.Equal(
            (1, 1),
            (await context
                .Set<ScimAccountRecord>()
                .CountAsync(cancellationToken), await context
                .Set<ScimDeliveryMessage>()
                .CountAsync(cancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RestartWithoutTheChannel_WrittenUserWithAQueuedDelivery_KeepsTheUserAndDelivers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        string id;
        await using (var before = await ScimFileLab.StartAsync(
            database,
            cancellationToken,
            configureServices: AddTargets))
        {
            id = Id(
                await RunAsync(
                    before,
                    Snapshot([User(1, "1001", "anna")]),
                    ScimSourceSyncMode.Complete,
                    cancellationToken),
                1);
        }

        // Act
        await using var after = await ScimFileLab.RestartWithoutAsync(
            database,
            ScimFileLab.MainChannel,
            cancellationToken,
            AddTargets);

        // Assert
        var user = await GetAsync(after, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal("anna", Text(user, "userName"));
        Assert.Equal([id], await DispatchAsync(after, cancellationToken));
        Assert.IsType<InvalidOperationException>(
            await Record.ExceptionAsync(() => RunAsync(
                after,
                Snapshot([User(1, "1001", "anna")]),
                ScimSourceSyncMode.Changes,
                cancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RestartWithoutTheChannel_UserItWrote_StaysWritableForAnotherChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using (var before = await ScimFileLab.StartAsync(database, cancellationToken))
        {
            await RunAsync(before, Snapshot([User(1, "1001", "anna")]), ScimSourceSyncMode.Complete, cancellationToken);
        }

        await using var after = await ScimFileLab.RestartWithoutAsync(
            database,
            ScimFileLab.MainChannel,
            cancellationToken);

        // Act
        var report = await after.RunAsync(
            Extra(),
            Snapshot([Extra(1, "1001", "de-DE", "C-1")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        var user = await GetAsync(after, ScimIdentityResourceTypes.User, Id(report, 1), cancellationToken);
        Assert.Equal(("anna", "de-DE"), (Text(user, "userName"), Text(user, "locale")));
    }

    /// <summary>Links an account to every User and queues a delivery of its name to a target.</summary>
    private static void AddTargets(
        IServiceCollection services
    )
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<DeliveredUsers>();
        services.AddScimTargetDelivery<ScimAdapterContext, DeliveredUsers>(ScimFileChannelValues.AccountDelivery);
        services.AddScimAccountProjection<ScimAdapterContext, FileAccounts>(
            new ScimAccountPolicy("tenant", "accounts", 1, "inventory", []));
    }

    /// <summary>Dispatches one queued delivery and lists the ids of the Users the target received.</summary>
    private static async Task<IReadOnlyList<string>> DispatchAsync(
        ScimFileLab lab,
        CancellationToken cancellationToken
    )
    {
        await using var scope = lab.CreateScope();
        await scope
            .ServiceProvider
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(scope.ServiceProvider)
            .DispatchAsync(cancellationToken);

        return scope.ServiceProvider.GetRequiredService<DeliveredUsers>()
            .Ids;
    }

    /// <summary>A target that confirms every delivery and records its User.</summary>
    private sealed class DeliveredUsers : IScimTargetReceiver
    {
        internal List<string> Ids { get; } = [];

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            Ids.Add(operation.ResourceId);

            return Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
        }
    }

    /// <summary>An application that links every User to an account of its own.</summary>
    [UsedImplicitly]
    private sealed class FileAccounts : IScimAccountHost<ScimAdapterContext>
    {
        public Task<ScimAccountIdentity?> ResolveAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAccountIdentity?>(new ScimAccountIdentity(userId, "first"));

        public Task<ScimLocalAccount> ReadAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => Task.FromResult(new ScimLocalAccount(true, false, true));

        public Task AuthorizeAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task ApplyAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;
    }
}
