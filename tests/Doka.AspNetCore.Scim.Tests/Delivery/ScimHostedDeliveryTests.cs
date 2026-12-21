using Doka.AspNetCore.Scim.Delivery;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Delivery;

public sealed class ScimHostedDeliveryTests
{
    [Fact]
    public async Task CreateUserAsync_DeliveryWorkerNotStarted_LeavesTheEffectUndelivered()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var recipient = new Received();
        using var host = await CreateHostAsync(connection, recipient, cancellationToken);

        // Act
        await CreateUserAsync(host, cancellationToken);

        // Assert
        Assert.False(recipient.Effect.Task.IsCompleted);
    }

    [Fact]
    public async Task StartAsync_CommittedOutboxEntry_DeliversTheAuthorizedFieldToTheTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var recipient = new Received();
        using var host = await CreateHostAsync(connection, recipient, cancellationToken);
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
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var log = new ScimTestLog();
        using var host = await CreateHostAsync(
            connection,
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
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var log = new ScimTestLog();
        using var host = await CreateHostAsync(connection, new Received(), cancellationToken, null, log);

        // Act
        await host.StartAsync(cancellationToken);
        await host.StopAsync(cancellationToken);

        // Assert
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == 4020);
    }

    private static async Task<IHost> CreateHostAsync(
        SqliteConnection connection,
        Received recipient,
        CancellationToken cancellationToken,
        ScimDeliveryWorkerOptions? worker = null,
        ScimTestLog? log = null
    )
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Services.AddDbContext<HostDb>(options => options.UseSqlite(connection, sqlite => sqlite.UseScim()));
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
                [new ScimFilterPath(null, "userName", null)]));

        builder.Services.AddScimDeliveryWorker(TimeSpan.FromMilliseconds(20));
        if (worker is not null)
        {
            builder.Services.AddSingleton(worker);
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

    private sealed class HostDb : DbContext
    {
        public HostDb(
            DbContextOptions<HostDb> options
        ) : base(options) { }
    }

    private sealed class Received
    {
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

            return Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
        }
    }
}
