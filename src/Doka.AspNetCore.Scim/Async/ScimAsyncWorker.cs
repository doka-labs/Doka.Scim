namespace Doka.AspNetCore.Scim.Async;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimAsyncWorker : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly ScimAsyncExecutor _executor;
    private readonly ScimFeatureActivation _features;
    private readonly ILogger<ScimAsyncWorker> _logger;
    private readonly ScimAsyncOptions _options;

    public ScimAsyncWorker(
        IServiceScopeFactory factory,
        ScimFeatureActivation features,
        TimeProvider clock,
        ScimAsyncOptions options,
        ILogger<ScimAsyncWorker> logger
    )
    {
        _features = features;
        _clock = clock;
        _options = options;
        _logger = logger;
        _executor = new ScimAsyncExecutor(
            factory,
            clock,
            options,
            new ScimAsyncExecutionHost(
                ScimAdmission.For,
                traceParent => ScimHostTelemetry.StartContinuation("scim.async.execute", traceParent),
                MountedCatalogs,
                Random.Shared.NextDouble),
            logger);
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        if (!_features.AsyncRuns)
        {
            _features.LogIdle(_logger, ScimFeatureActivation.Async);

            return;
        }

        using var timer = new PeriodicTimer(_options.WorkerInterval, _clock);
        do
        {
            try
            {
                await _executor
                    .RunPassAsync(stoppingToken)
                    .ConfigureAwait(false);
            }
            catch when (!stoppingToken.IsCancellationRequested)
            {
                // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out
                // of the log because host and store exceptions can carry protected request data.
                BatchFailure(_logger);
            }
        } while (await timer
            .WaitForNextTickAsync(stoppingToken)
            .ConfigureAwait(false));
    }

    /// <summary>Lists the catalog of every endpoint at the route that serves the method, in endpoint order.</summary>
    private static ScimResourceCatalog?[] MountedCatalogs(
        IServiceProvider services,
        string route,
        string method
    ) => services
        .GetRequiredService<EndpointDataSource>()
        .Endpoints
        .OfType<RouteEndpoint>()
        .Where(endpoint => endpoint.RoutePattern.RawText == route
            && (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()
                    ?.HttpMethods is not { Count: > 0 } methods
                || methods.Contains(method, StringComparer.OrdinalIgnoreCase)))
        .Select(endpoint => endpoint.Metadata.GetMetadata<ScimResourceCatalog>())

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    [LoggerMessage(
        1,
        LogLevel.Error,
        "Asynchronous SCIM work scan failed. Pending operations remain available for recovery.")]
    private static partial void BatchFailure(
        ILogger logger
    );
}
