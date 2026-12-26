namespace Doka.AspNetCore.Scim.Delivery;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimDeliveryWorker : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly IServiceScopeFactory _factory;
    private readonly ScimFeatureActivation _features;
    private readonly ILogger<ScimDeliveryWorker> _logger;
    private readonly ScimDeliveryPoll _poll;
    private readonly IEnumerable<IScimDeliveryRegistration> _registrations;

    public ScimDeliveryWorker(
        IServiceScopeFactory factory,
        IServiceProvider services,
        IEnumerable<IScimDeliveryRegistration> registrations,
        ScimDeliveryPoll poll,
        TimeProvider clock,
        ILogger<ScimDeliveryWorker> logger
    )
    {
        _factory = factory;
        _features = ScimFeatureActivation.For(services);
        _registrations = registrations;
        _poll = poll;
        _clock = clock;
        _logger = logger;
    }

    protected override Task ExecuteAsync(
        CancellationToken stoppingToken
    )
    {
        if (!_features.DispatchesDeliveries)
        {
            _features.LogIdle(_logger, ScimFeatureActivation.DeliveryWorker);

            return Task.CompletedTask;
        }

        return Task.WhenAll(_registrations.Select(registration => RunTargetAsync(registration, stoppingToken)));
    }

    private async Task RunTargetAsync(
        IScimDeliveryRegistration registration,
        CancellationToken cancellationToken
    )
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            IScimDeliveryDispatcher? dispatcher = null;
            try
            {
                await using var scope = _factory.CreateAsyncScope();
                dispatcher = registration.Resolve(scope.ServiceProvider);
                var result = await dispatcher
                    .DispatchAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (result == ScimDeliveryProgress.Confirmed)
                {
                    continue;
                }

                if (result == ScimDeliveryProgress.Blocked)
                {
                    var subject = dispatcher.Subject;
                    ReportBlocked(_logger, subject.MessageId, subject.OperationId, subject.Target, subject.Mapping);
                }
            }
            catch when (!cancellationToken.IsCancellationRequested)
            {
                // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out
                // of the log because host and store exceptions can carry protected request data.
                var subject = dispatcher?.Subject;
                ReportFailure(_logger, subject?.MessageId, subject?.OperationId, subject?.Target, subject?.Mapping);
            }

            await Task
                .Delay(_poll.Interval, _clock, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    [LoggerMessage(
        1101,
        LogLevel.Warning,
        "A durable SCIM target delivery requires reconciliation. Message {MessageId} of operation {OperationId} for "
        + "target {Target} mapping {Mapping}.")]
    private static partial void ReportBlocked(
        ILogger logger,
        string? messageId,
        string? operationId,
        string target,
        string mapping
    );

    [LoggerMessage(
        1102,
        LogLevel.Error,
        "A durable SCIM target dispatch cycle failed. Message {MessageId} of operation {OperationId} for target "
        + "{Target} mapping {Mapping}.")]
    private static partial void ReportFailure(
        ILogger logger,
        string? messageId,
        string? operationId,
        string? target,
        string? mapping
    );
}
