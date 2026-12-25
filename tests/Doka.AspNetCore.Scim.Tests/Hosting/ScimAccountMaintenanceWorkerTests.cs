using Doka.Scim.Protocol.Accounts;
using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimAccountMaintenanceWorkerTests
{
    private const int FailureEvent = 7302;

    [Fact]
    public async Task StartAsync_NoAccountProjectionRegistered_Ends()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var host = Build(null, new ScimTestLog());
        var worker = Worker(host);

        // Act
        await worker.StartAsync(cancellationToken);

        // Assert
        var execution = Assert.IsType<Task>(worker.ExecuteTask, exactMatch: false);
        await execution.WaitAsync(TimeSpan.FromMinutes(1), cancellationToken);
        Assert.True(execution.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task StartAsync_ExpiryPassFails_StillRemovesDueDataWithAScopeOfItsOwn()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var removal = new Removal();
        using var host = Build(removal, new ScimTestLog());
        var worker = Worker(host);

        // Act
        await worker.StartAsync(cancellationToken);
        var usable = await removal.Ran.Task.WaitAsync(TimeSpan.FromMinutes(1), cancellationToken);
        await worker.StopAsync(cancellationToken);

        // Assert
        Assert.True(usable);
    }

    [Fact]
    public async Task StartAsync_ExpiryPassFails_LogsNoExceptionText()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        using var host = Build(new Removal(), log);
        var worker = Worker(host);

        // Act
        await worker.StartAsync(cancellationToken);
        await log
            .WaitForAsync(FailureEvent, cancellationToken)
            .WaitAsync(TimeSpan.FromMinutes(1), cancellationToken);

        await worker.StopAsync(cancellationToken);

        // Assert
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Message.Contains(FailingExpiry.Secret, StringComparison.Ordinal));
    }

    private static IHost Build(
        Removal? removal,
        ScimTestLog log
    )
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(log);
        builder.Services.AddScimProvider();
        if (removal is not null)
        {
            builder.Services.AddScoped<StoreState>();
            builder.Services.AddScoped<IScimAccountOverrideMaintenance, FailingExpiry>();
            builder.Services.AddSingleton(removal);
            builder.Services.AddScoped<IScimAccountDataMaintenance, DataRemoval>();
        }

        return builder.Build();
    }

    private static BackgroundService Worker(
        IHost host
    ) => host
        .Services
        .GetServices<IHostedService>()
        .OfType<BackgroundService>()
        .Single(service => service.GetType()
                .Name
            == "ScimAccountMaintenanceWorker");

    /// <summary>
    ///     Stands for the store of a scope, which a failed pass leaves unusable. It can only be disposed
    ///     asynchronously, as a service of the host may be.
    /// </summary>
    private sealed class StoreState : IAsyncDisposable
    {
        internal bool Unusable { get; set; }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Removal
    {
        internal TaskCompletionSource<bool> Ran { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class FailingExpiry : IScimAccountOverrideMaintenance
    {
        internal const string Secret = "protected-value";

        private readonly StoreState _state;

        public FailingExpiry(
            StoreState state
        )
        {
            _state = state;
        }

        public Task<int> ExpireDueAsync(
            int maximumAccounts,
            CancellationToken cancellationToken
        )
        {
            _state.Unusable = true;

            throw new InvalidOperationException(Secret);
        }
    }

    private sealed class DataRemoval : IScimAccountDataMaintenance
    {
        private readonly Removal _removal;
        private readonly StoreState _state;

        public DataRemoval(
            StoreState state,
            Removal removal
        )
        {
            _state = state;
            _removal = removal;
        }

        public Task<int> PurgeDueAsync(
            int maximumRows,
            CancellationToken cancellationToken
        )
        {
            _removal.Ran.TrySetResult(!_state.Unusable);

            return Task.FromResult(0);
        }
    }
}
