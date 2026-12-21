namespace Doka.AspNetCore.Scim.Accounts;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimAccountOverrideWorker : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly IServiceScopeFactory _factory;
    private readonly ILogger<ScimAccountOverrideWorker> _logger;

    public ScimAccountOverrideWorker(
        IServiceScopeFactory factory,
        TimeProvider clock,
        ILogger<ScimAccountOverrideWorker> logger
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
            var expired = 0;
            await using var scope = _factory.CreateAsyncScope();
            var targets = scope
                .ServiceProvider
                .GetServices<IScimAccountOverrideMaintenance>()
                .ToArray();

            if (targets.Length == 0)
            {
                return;
            }

            foreach (var target in targets)
            {
                try
                {
                    expired += await target
                        .ExpireDueAsync(32, stoppingToken)
                        .ConfigureAwait(false);
                }
                catch when (!stoppingToken.IsCancellationRequested)
                {
                    // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays
                    // out of the log because host and store exceptions can carry protected request data.
                    RecordFailure(_logger);
                }
            }

            if (expired == 0)
            {
                await Task
                    .Delay(TimeSpan.FromMinutes(1), _clock, stoppingToken)
                    .ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(
        EventId = 7302,
        Level = LogLevel.Error,
        Message = "SCIM status override expiry failed for a configured target. The next pass will retry.")]
    private static partial void RecordFailure(
        ILogger logger
    );
}
