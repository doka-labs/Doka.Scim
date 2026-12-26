using Doka.AspNetCore.Scim.Delivery;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Delivery;

public sealed class ScimHostedDeliveryTests
{
    [Fact]
    public async Task CreateUserAsync_DeliveryWorkerNotStarted_LeavesTheOutboxEntryPending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var recipient = new Received();
        using var host = await CreateHostAsync(database, recipient, cancellationToken);

        // Act
        await CreateUserAsync(host, cancellationToken);

        // Assert
        var stored = await ReadMessageAsync(host, cancellationToken);
        Assert.False(recipient.Effect.Task.IsCompleted);
        Assert.Equal(("Pending", 0, true), (stored.State, stored.Attempts, stored.PayloadAvailable));
    }

    [Fact]
    public async Task StartAsync_TargetRefusesTheMessage_LogsTheIdentifiersOfTheBlockedMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var log = new ScimTestLog();
        var recipient = new Received { Outcome = ScimTargetOutcome.Permanent };
        using var host = await CreateHostAsync(database, recipient, cancellationToken, null, log);
        await CreateUserAsync(host, cancellationToken);
        var message = (await ReadMessageAsync(host, cancellationToken)).Operation;

        // Act
        await host.StartAsync(cancellationToken);
        await log.WaitForAsync(entry => entry.EventId == 1101, cancellationToken);
        await host.StopAsync(cancellationToken);

        // Assert
        var text = log.Entries.First(entry => entry.EventId == 1101)
            .Message;

        Assert.Equal(
            "A durable SCIM target delivery requires reconciliation. Message "
            + message.MessageId
            + " of operation "
            + message.OperationId
            + " for target application mapping names.",
            text);
    }

    [Fact]
    public async Task StartAsync_DispatchCycleFails_LogsTheMessageWithoutTheErrorText()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var log = new ScimTestLog();
        using var host = await CreateHostAsync(
            database,
            new Received(),
            cancellationToken,
            null,
            log,
            new FailingDispatcher());

        // Act
        await host.StartAsync(cancellationToken);
        await log.WaitForAsync(entry => entry.EventId == 1102, cancellationToken);
        await host.StopAsync(cancellationToken);

        // Assert
        var text = log.Entries.First(entry => entry.EventId == 1102)
            .Message;

        Assert.Equal(
            "A durable SCIM target dispatch cycle failed. Message message-1 of operation operation-1 for target "
            + "application mapping failing.",
            text);
    }

    [Fact]
    public async Task StartAsync_CommittedOutboxEntry_DeliversTheAuthorizedFieldToTheTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var recipient = new Received();
        using var host = await CreateHostAsync(database, recipient, cancellationToken);
        await CreateUserAsync(host, cancellationToken);

        // Act
        await host.StartAsync(cancellationToken);
        string delivered;
        try
        {
            delivered = await recipient.Effect.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            await host.StopAsync(cancellationToken);
        }

        // Assert
        Assert.Equal("alice", delivered);
    }

    [Fact]
    public async Task StartAsync_DeliveryWorkerDisabled_EndsTheWorkerWithTheIdleNotice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var log = new ScimTestLog();
        using var host = await CreateHostAsync(
            database,
            new Received(),
            cancellationToken,
            new ScimDeliveryWorkerOptions { Enabled = false },
            log);

        // Act
        await host.StartAsync(cancellationToken);

        // WHY: The worker logs from its execution, which the host starts on the thread pool; stopping first could
        // cancel that execution before it logs.
        await log.WaitForAsync(
            entry => entry.EventId == 4020 && entry.Message.Contains("deliveryWorker", StringComparison.Ordinal),
            cancellationToken);

        await host.StopAsync(cancellationToken);

        // Assert
        Assert.Contains(
            log.Entries,
            entry => entry.EventId == 4020 && entry.Message.Contains("deliveryWorker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StartAsync_DeliveryWorkerEnabled_StartsTheWorkerWithoutTheIdleNotice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var log = new ScimTestLog();
        using var host = await CreateHostAsync(database, new Received(), cancellationToken, null, log);

        // Act
        await host.StartAsync(cancellationToken);
        await host.StopAsync(cancellationToken);

        // Assert
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == 4020);
    }

    private static async Task<IHost> CreateHostAsync(
        ScimSqliteFile database,
        Received recipient,
        CancellationToken cancellationToken,
        ScimDeliveryWorkerOptions? worker = null,
        ScimTestLog? log = null,
        IScimDeliveryRegistration? additional = null
    )
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Services.AddScimTestBudget();
        builder.Services.AddDbContext<HostDb>(options => options.UseSqlite(
            database.ConnectionString,
            sqlite => sqlite.UseScim()));

        builder.Services.AddScimResourceStore<HostDb>();
        builder.Services.AddSingleton(recipient);
        builder.Services.AddScimTargetDelivery<HostDb, Target>(
            new ScimDeliveryProfile(
                "tenant",
                "idp",
                "application",
                "names",
                1,
                ScimIdentityResourceTypes.User,
                [new ScimFilterPath(null, "userName", null)]),

            // WHY: A busy machine must not let a running delivery lose its lease or use up its budget.
            new ScimDeliveryOptions
            {
                Budget = TimeSpan.FromDays(2),
                Lease = TimeSpan.FromDays(1),
            });

        builder.Services.AddScimDeliveryWorker(TimeSpan.FromMilliseconds(20));
        if (worker is not null)
        {
            builder.Services.AddSingleton(worker);
        }

        if (additional is not null)
        {
            builder.Services.AddSingleton(additional);
        }

        if (log is not null)
        {
            builder.Logging.AddProvider(log);
        }

        var host = builder.Build();
        using var setup = host.Services.CreateScope();
        await setup
            .ServiceProvider
            .GetRequiredService<HostDb>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        return host;
    }

    private static async Task CreateUserAsync(
        IHost host,
        CancellationToken cancellationToken
    )
    {
        using var scope = host.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceStore>();
        await store.CreateUserAsync(
            new ScimProvisioningScope("tenant", "idp", "actor"),
            new ScimUserCreate("alice", "hidden"),
            cancellationToken);
    }

    private static async Task<ScimTargetDeliveryStatus> ReadMessageAsync(
        IHost host,
        CancellationToken cancellationToken
    )
    {
        using var scope = host.Services.CreateScope();
        var id = await scope
            .ServiceProvider
            .GetRequiredService<HostDb>()
            .Set<ScimDeliveryMessage>()
            .Select(row => EF.Property<string>(row, "Id"))
            .SingleAsync(cancellationToken);

        var dispatcher = (EfScimDeliveryDispatcher<HostDb>)scope
            .ServiceProvider
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(scope.ServiceProvider);

        return await dispatcher.InspectAsync(
                new ScimProvisioningScope("tenant", "idp", "actor"),
                id,
                new Administration(),
                cancellationToken)
            ?? throw new InvalidOperationException("The stored message cannot be inspected.");
    }

    private sealed class Administration : IScimTargetAdministration
    {
        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => true;

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetStreamKey stream
        ) => true;

        public bool CanReconcile(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => false;

        public Task<ScimVerifiedTargetEffect?> VerifyAppliedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimVerifiedTargetEffect?>(null);
    }

    /// <summary>A delivery whose store fails after a message was claimed.</summary>
    private sealed class FailingDispatcher : IScimDeliveryRegistration, IScimDeliveryDispatcher
    {
        public ScimDeliverySubject Subject { get; } = new("application", "failing", "message-1", "operation-1");

        public Task<ScimDeliveryProgress> DispatchAsync(
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The store failed with protected values.");

        public IScimDeliveryDispatcher Resolve(
            IServiceProvider services
        ) => this;
    }

    private sealed class HostDb : DbContext
    {
        public HostDb(
            DbContextOptions<HostDb> options
        ) : base(options) { }
    }

    private sealed class Received
    {
        internal ScimTargetOutcome Outcome { get; init; } = ScimTargetOutcome.Confirmed;
        internal TaskCompletionSource<string> Effect { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // WHY: The delivery registration creates the receiver through dependency injection.
    [UsedImplicitly]
    private sealed class Target : IScimTargetReceiver
    {
        private readonly Received _received;

        public Target(
            Received received
        )
        {
            _received = received;
        }

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(operation is { Target: "application", Tenant: "tenant" } && fields.Count == 1);

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            var field = values
                .EnumerateObject()
                .Single();

            if (field.Name != ScimIdentitySchemas.User.Id + ":userName")
            {
                throw new InvalidOperationException("The target received a field other than the user name.");
            }

            _received.Effect.TrySetResult(Assert.IsType<string>(field.Value.GetString(), exactMatch: false));

            return Task.FromResult(new ScimTargetResult(_received.Outcome));
        }
    }
}
