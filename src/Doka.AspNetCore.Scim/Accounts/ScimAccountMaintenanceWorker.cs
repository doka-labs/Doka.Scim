namespace Doka.AspNetCore.Scim.Accounts;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimAccountMaintenanceWorker : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly IServiceScopeFactory _factory;
    private readonly ILogger<ScimAccountMaintenanceWorker> _logger;

    public ScimAccountMaintenanceWorker(
        IServiceScopeFactory factory,
        TimeProvider clock,
        ILogger<ScimAccountMaintenanceWorker> logger
    )
    {
        _factory = factory;
        _clock = clock;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var overrides = await CountAsync<IScimAccountOverrideMaintenance>()
                .ConfigureAwait(false);

            var data = await CountAsync<IScimAccountDataMaintenance>()
                .ConfigureAwait(false);

            if (overrides == 0
                && data == 0)
            {
                return;
            }

            var completed = 0;
            for (var index = 0; index < overrides; index++)
            {
                completed += await RunAsync<IScimAccountOverrideMaintenance>(
                        index,
                        (target, token) => target.ExpireDueAsync(32, token),
                        stoppingToken)
                    .ConfigureAwait(false);
            }

            for (var index = 0; index < data; index++)
            {
                completed += await RunAsync<IScimAccountDataMaintenance>(
                        index,
                        (target, token) => target.PurgeDueAsync(256, token),
                        stoppingToken)
                    .ConfigureAwait(false);
            }

            if (completed == 0)
            {
                await Task
                    .Delay(TimeSpan.FromMinutes(1), _clock, stoppingToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task<int> CountAsync<TMaintenance>()
        where TMaintenance : notnull
    {
        await using var scope = _factory.CreateAsyncScope();

        return scope
            .ServiceProvider
            .GetServices<TMaintenance>()
            .Count();
    }

    /// <summary>
    ///     Runs one pass in its own scope. A failed pass leaves its store unusable, so a shared scope would make every
    ///     later pass fail as well.
    /// </summary>
    private async Task<int> RunAsync<TMaintenance>(
        int index,
        Func<TMaintenance, CancellationToken, Task<int>> pass,
        CancellationToken stoppingToken
    )
        where TMaintenance : notnull
    {
        try
        {
            await using var scope = _factory.CreateAsyncScope();
            var target = scope
                .ServiceProvider
                .GetServices<TMaintenance>()
                .ElementAt(index);

            return await pass(target, stoppingToken)
                .ConfigureAwait(false);
        }
        catch when (!stoppingToken.IsCancellationRequested)
        {
            // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays
            // out of the log because host and store exceptions can carry protected request data.
            RecordFailure(_logger);

            return 0;
        }
    }

    [LoggerMessage(
        EventId = 7302,
        Level = LogLevel.Error,
        Message = "SCIM account maintenance failed for a configured target. The next pass will retry.")]
    private static partial void RecordFailure(
        ILogger logger
    );
}
