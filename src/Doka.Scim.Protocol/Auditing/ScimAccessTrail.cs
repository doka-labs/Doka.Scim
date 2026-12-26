namespace Doka.Scim.Protocol.Auditing;

/// <summary>Hands every access to the audit consumer of the host exactly once.</summary>
internal sealed partial class ScimAccessTrail
{
    // WHY: A request, a file run and an accepted operation call the resource service and the search of the store as
    // well. The mark flows into these calls, so that only the outermost access is observed.
    private static readonly AsyncLocal<bool> s_observed = new();

    private readonly TimeProvider _clock;
    private readonly Func<IScimAccessAudit?> _consumer;
    private readonly Func<ILoggerFactory?> _loggers;

    /// <summary>Creates the trail over the consumer that the host registered.</summary>
    /// <param name="consumer">Resolves the consumer when an access ends, or returns null without one.</param>
    /// <param name="loggers">Resolves the logger of a failed consumer.</param>
    /// <param name="clock">The clock of the observations.</param>
    internal ScimAccessTrail(
        Func<IScimAccessAudit?> consumer,
        Func<ILoggerFactory?> loggers,
        TimeProvider clock
    )
    {
        _consumer = consumer;
        _loggers = loggers;
        _clock = clock;
    }

    /// <summary>Gets whether an access that starts now is observed on its own.</summary>
    internal bool IsActive => !s_observed.Value && _consumer() is not null;

    /// <summary>Creates the trail over the services of one scope.</summary>
    internal static ScimAccessTrail Of(
        IServiceProvider services
    ) => new(
        services.GetService<IScimAccessAudit>,
        services.GetService<ILoggerFactory>,
        services.GetService<TimeProvider>() ?? TimeProvider.System);

    /// <summary>Marks the rest of the calling asynchronous flow as part of an observed access.</summary>
    internal static void MarkObserved() => s_observed.Value = true;

    /// <summary>
    ///     Runs an access and records how it ended, unless it is part of another observed access or no consumer is
    ///     registered.
    /// </summary>
    internal async Task<TResult> ObserveAsync<TResult>(
        ScimAccessCall call,
        ScimAccessEvidence evidence,
        Func<Task<TResult>> run,
        CancellationToken cancellationToken
    )
    {
        if (!IsActive)
        {
            return await run()
                .ConfigureAwait(false);
        }

        MarkObserved();
        var outcome = ScimAccessOutcomes.Unknown;
        int? status = null;
        try
        {
            var result = await run()
                .ConfigureAwait(false);

            outcome = result is null
                ? ScimAccessOutcomes.Unavailable
                : ScimAccessOutcomes.Completed;

            status = call.AnsweredStatus;

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = ScimAccessOutcomes.Canceled;
            throw;
        }
        catch (ScimProtocolException error)
        {
            outcome = ScimAccessOutcomes.Of(error.Status);
            throw;
        }
        catch (HttpRequestException error)
        {
            status = (int?)error.StatusCode;
            outcome = status >= ScimHttpStatusCodes.BadRequest
                ? ScimAccessOutcomes.Of(status.Value)
                : ScimAccessOutcomes.TechnicalFailure;

            throw;
        }
        finally
        {
            await RecordAsync(call, outcome, status, evidence)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Hands one ended access to the consumer.</summary>
    internal async Task RecordAsync(
        ScimAccessCall call,
        string outcome,
        int? status,
        ScimAccessEvidence evidence
    )
    {
        // WHY: A consumer that stores its records through the resource service must not observe itself.
        MarkObserved();
        try
        {
            if (_consumer() is { } consumer)
            {
                await consumer
                    .RecordAsync(call.End(_clock.GetUtcNow(), outcome, status, evidence), CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
            // WHY: The audit runs after the access ended, and a failing audit consumer must not replace its outcome or
            // its original error. Only the correlation is logged, because consumer exceptions can carry the observed
            // request data.
            if (_loggers() is { } loggers)
            {
                AuditFailed(loggers.CreateLogger<ScimAccessTrail>(), call.CorrelationId);
            }
        }
    }

    [LoggerMessage(
        EventId = 1600,
        EventName = "ScimAccessAuditFailure",
        Level = LogLevel.Error,
        Message = "Access audit failed for SCIM correlation {CorrelationId}.")]
    private static partial void AuditFailed(
        ILogger logger,
        Guid correlationId
    );
}
