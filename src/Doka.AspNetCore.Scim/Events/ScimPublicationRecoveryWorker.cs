namespace Doka.AspNetCore.Scim.Events;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimPublicationRecoveryWorker : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly IServiceScopeFactory _factory;
    private readonly ScimFeatureActivation _features;
    private readonly ILogger<ScimPublicationRecoveryWorker> _logger;

    public ScimPublicationRecoveryWorker(
        IServiceScopeFactory factory,
        ScimFeatureActivation features,
        TimeProvider clock,
        ILogger<ScimPublicationRecoveryWorker> logger
    )
    {
        _factory = factory;
        _features = features;
        _clock = clock;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        if (!_features.Recovers)
        {
            _features.LogIdle(_logger, ScimFeatureActivation.Recovery);

            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), _clock);
        do
        {
            try
            {
                await ScimPublicationRecoveryPass
                    .RunAsync(_factory, _logger, stoppingToken)
                    .ConfigureAwait(false);
            }
            catch when (!stoppingToken.IsCancellationRequested)
            {
                // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out
                // of the log because host and store exceptions can carry protected request data.
                RecoveryFailed(_logger);
            }
        } while (await timer
            .WaitForNextTickAsync(stoppingToken)
            .ConfigureAwait(false));
    }

    [LoggerMessage(
        1103,
        LogLevel.Error,
        "The recovery of blocked publications could not list its feeds. The publications stay blocked.")]
    private static partial void RecoveryFailed(
        ILogger logger
    );
}
