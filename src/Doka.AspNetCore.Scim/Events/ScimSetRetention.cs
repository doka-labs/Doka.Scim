namespace Doka.AspNetCore.Scim.Events;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimSetRetention : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly IServiceScopeFactory _factory;
    private readonly ScimFeatureActivation _features;
    private readonly ILogger<ScimSetRetention> _logger;
    private readonly ScimSetTransportOptions _options;

    public ScimSetRetention(
        IServiceScopeFactory factory,
        ScimFeatureActivation features,
        TimeProvider clock,
        ScimSetTransportOptions options,
        ILogger<ScimSetRetention> logger
    )
    {
        _factory = factory;
        _features = features;
        _clock = clock;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        // WHY: Stored tokens exist only once publication or delivery contracts are registered. Without them the
        // worker would only issue empty queries.
        if (!_features.RetainsEvents)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), _clock);
        while (await timer
            .WaitForNextTickAsync(stoppingToken)
            .ConfigureAwait(false))
        {
            try
            {
                await using var di = _factory.CreateAsyncScope();
                await ScimSetRetentionPass
                    .RunAsync(di.ServiceProvider, _options, stoppingToken)
                    .ConfigureAwait(false);
            }
            catch when (!stoppingToken.IsCancellationRequested)
            {
                // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out
                // of the log because host and store exceptions can carry protected request data.
                RecordFailure(_logger);
            }
        }
    }

    [LoggerMessage(
        EventId = 1107,
        EventName = "SetRetentionFailure",
        Level = LogLevel.Error,
        Message = "Security event retention maintenance failed.")]
    private static partial void RecordFailure(
        ILogger logger
    );
}
