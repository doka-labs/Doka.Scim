namespace Doka.AspNetCore.Scim.Journal;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class ScimJournalWorker : BackgroundService
{
    private readonly TimeProvider _clock;
    private readonly IServiceScopeFactory _factory;
    private readonly ILogger<ScimJournalWorker> _logger;

    public ScimJournalWorker(
        IServiceScopeFactory factory,
        TimeProvider clock,
        ILogger<ScimJournalWorker> logger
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
            try
            {
                await using var scope = _factory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<IScimJournalMaintenance>();
                if (await store
                        .PurgeDueAsync(128, stoppingToken)
                        .ConfigureAwait(false)
                    > 0)
                {
                    continue;
                }
            }
            catch when (stoppingToken.IsCancellationRequested)
            {
                // WHY: A pass the shutdown interrupts can fail with a store or disposal error instead of a
                // cancellation. The host stops, so the worker ends instead of reporting the pass as a host failure.
                return;
            }
            catch
            {
                // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out
                // of the log because host and store exceptions can carry protected request data.
                RecordFailure(_logger);
            }

            await Task
                .Delay(TimeSpan.FromMinutes(1), _clock, stoppingToken)
                .ConfigureAwait(false);
        }
    }

    [LoggerMessage(
        EventId = 7301,
        Level = LogLevel.Error,
        Message = "SCIM journal retention failed. The next pass will retry.")]
    private static partial void RecordFailure(
        ILogger logger
    );
}
