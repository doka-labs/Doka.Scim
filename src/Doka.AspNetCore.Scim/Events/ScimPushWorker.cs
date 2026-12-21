namespace Doka.AspNetCore.Scim.Events;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimPushWorker : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly ScimFeatureActivation _features;
    private readonly ILogger<ScimPushWorker> _logger;
    private readonly ScimPushPass _pass;

    public ScimPushWorker(
        IServiceScopeFactory factory,
        ScimFeatureActivation features,
        TimeProvider clock,
        ILogger<ScimPushWorker> logger
    )
    {
        _features = features;
        _clock = clock;
        _logger = logger;
        _pass = new ScimPushPass(
            factory,
            (services, feed, cancellationToken) => services
                .GetRequiredService<ScimSetTransport>()
                .SendNextAsync(feed.Caller, feed.FeedId, cancellationToken),
            logger);
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        if (!_features.Pushes)
        {
            _features.LogIdle(_logger, ScimFeatureActivation.Push);

            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250), _clock);
        do
        {
            try
            {
                await _pass
                    .RunAsync(stoppingToken)
                    .ConfigureAwait(false);
            }
            catch when (!stoppingToken.IsCancellationRequested)
            {
                // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out
                // of the log because host and store exceptions can carry protected request data.
                ScanFailed(_logger);
            }
        } while (await timer
            .WaitForNextTickAsync(stoppingToken)
            .ConfigureAwait(false));
    }

    [LoggerMessage(1105, LogLevel.Error, "Security event push coordination could not finish.")]
    private static partial void ScanFailed(
        ILogger logger
    );
}
