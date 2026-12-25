namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Claims and confirms durable application deliveries for an explicitly registered target; no broker is
/// required.</summary>
[PublicAPI]
public sealed partial class EfScimDeliveryDispatcher<TContext> : IScimDeliveryDispatcher
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly string _destination;
    private readonly string _fingerprint;
    private readonly IScimIncidentSink? _notices;
    private readonly ScimDeliveryOptions _options;
    private readonly string _pipeline;
    private readonly ScimDeliveryRoute _profile;
    private readonly IScimTargetReceiver _receiver;
    private readonly Func<CancellationToken, Task>? _receiverCleanup;
    private readonly IScimTargetRecovery? _recovery;
    private readonly string _targetLock;
    private readonly IQueryable<string>? _withdrawnOperations;
    private readonly EfScimStore<TContext> _writer;

    /// <summary>Uses the authoritative SCIM write transaction for claims and acknowledgements, with target I/O outside
    /// it.</summary>
    public EfScimDeliveryDispatcher(
        EfScimStore<TContext> writer,
        ScimDeliveryProfile profile,
        IScimTargetReceiver receiver,
        TimeProvider clock,
        ScimDeliveryOptions options,
        IScimTargetRecovery? recovery = null,
        IScimIncidentSink? notices = null
    ) : this(
        writer,
        ScimDeliveryRoute.From(profile),
        receiver,
        clock,
        options,
        recovery,
        notices) { }

    internal EfScimDeliveryDispatcher(
        EfScimStore<TContext> writer,
        ScimDeliveryRoute profile,
        IScimTargetReceiver receiver,
        TimeProvider clock,
        ScimDeliveryOptions options,
        IScimTargetRecovery? recovery = null,
        IScimIncidentSink? notices = null,
        Func<CancellationToken, Task>? receiverCleanup = null,
        IQueryable<string>? withdrawnOperations = null
    )
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(receiver);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _writer = writer;
        _profile = profile;
        _receiver = receiver;
        _recovery = recovery ?? receiver as IScimTargetRecovery;
        _notices = notices;
        _receiverCleanup = receiverCleanup;
        _withdrawnOperations = withdrawnOperations;
        _clock = clock;
        _options = options;
        _destination = profile.DestinationKey();
        _targetLock = profile.TargetLockKey();
        Subject = new ScimDeliverySubject(profile.Target, profile.Mapping);
        _fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(options)));
        _pipeline = ScimIdentityReservation.KeyFor(_destination, profile.Mapping, profile.Kind);
    }

    /// <summary>Gets the recovery host of a repair, which runs only when a recovery host is configured.</summary>
    private IScimTargetRecovery Recovery => _recovery
        ?? throw new InvalidOperationException("Target repairs run only with a configured recovery host.");

    private TContext Context => _writer.Context;

    /// <inheritdoc />
    public ScimDeliverySubject Subject { get; private set; }

    /// <inheritdoc />
    public async Task<ScimDeliveryProgress> DispatchAsync(
        CancellationToken cancellationToken
    )
    {
        Subject = new ScimDeliverySubject(_profile.Target, _profile.Mapping);
        var scope = new ScimProvisioningScope(_profile.Tenant, _profile.Source, "scim-delivery");
        try
        {
            return await DispatchMessageAsync(scope, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            // WHY: The cleanup follows the delivery in units of its own, so neither can stop the other.
            if (!cancellationToken.IsCancellationRequested)
            {
                await CleanUpAsync(scope, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task<ScimDeliveryProgress> DispatchMessageAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        await MaintainRecoveryAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        ClaimResult acquired;
        try
        {
            acquired = await RunTargetMutationAsync(scope, ClaimAsync, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException ex) when (IsClaimLoss(ex))
        {
            return ScimDeliveryProgress.ClaimLost;
        }

        if (acquired.Item is { } item)
        {
            Subject = Subject with
            {
                MessageId = item.Id,
                OperationId = item.OperationId,
            };
        }

        if (acquired.Claim is not { } claim)
        {
            if (acquired.Progress == ScimDeliveryProgress.Blocked)
            {
                await SendNoticeAsync(scope, cancellationToken)
                    .ConfigureAwait(false);
            }

            return acquired.Progress;
        }

        var (result, reason) = await AttemptDeliveryAsync(claim, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var progress = await RunTargetMutationAsync(
                    scope,
                    (session, unitCancellationToken) => FinishAsync(
                        session,
                        claim,
                        result,
                        reason,
                        unitCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);

            if (progress == ScimDeliveryProgress.Blocked)
            {
                await SendNoticeAsync(scope, cancellationToken)
                    .ConfigureAwait(false);
            }

            return progress;
        }
        catch (ScimProtocolException ex) when (IsClaimLoss(ex))
        {
            return ScimDeliveryProgress.ClaimLost;
        }
    }

    /// <summary>Checks the claimed message and hands it to the receiver; returns the outcome to record and the reason
    /// of an outcome this dispatcher decided itself.</summary>
    private async Task<(ScimTargetResult Result, string? Reason)> AttemptDeliveryAsync(
        Claim claim,
        CancellationToken cancellationToken
    )
    {
        if (claim.Operation.Generation != _profile.Generation)
        {
            return (new ScimTargetResult(ScimTargetOutcome.Permanent), "mapping-generation");
        }

        if (claim.CollectionKey != _profile.CollectionKey)
        {
            return (new ScimTargetResult(ScimTargetOutcome.Permanent), "collection-evidence-unavailable");
        }

        try
        {
            var fields = ScimJsonValues.Required<string[]>(claim.Fields);
            if (!await _receiver
                .IsAuthorizedAsync(claim.Operation, fields, cancellationToken)
                .ConfigureAwait(false))
            {
                return (new ScimTargetResult(ScimTargetOutcome.Permanent), "authorization");
            }
        }
        catch (Exception ex) when (IsHostFailure(ex, cancellationToken))
        {
            // WHY: The target has received nothing yet, so the attempt is safe to repeat and leaves no doubt.
            return (new ScimTargetResult(ScimTargetOutcome.Transient), "authorization-unavailable");
        }

        using var payload = JsonDocument.Parse(claim.Payload);
        using var activity = ScimTelemetry.StartContinuation("scim.delivery.deliver", claim.TraceParent);
        try
        {
            return (await _receiver
                .DeliverAsync(claim.Operation, payload.RootElement, cancellationToken)
                .ConfigureAwait(false), null);
        }
        catch (Exception ex) when (IsHostFailure(ex, cancellationToken))
        {
            return (new ScimTargetResult(ScimTargetOutcome.Unknown), null);
        }
    }

    /// <summary>Returns whether a failure of host code is an outcome to record rather than the end of this
    /// pass.</summary>

    // WHY: A host client reports its own timeout as a cancellation, such as HttpClient with a
    // TaskCanceledException. Only the cancellation of the pass itself may leave the attempt without an outcome.
    private static bool IsHostFailure(
        Exception error,
        CancellationToken cancellationToken
    ) => error is not OutOfMemoryException
        && (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested);

    /// <summary>Returns whether another worker changed the state this unit decided on.</summary>
    private static bool IsClaimLoss(
        ScimProtocolException error
    ) => error.Status == ScimHttpStatusCodes.PreconditionFailed
        || error is EfScimStore<TContext>.RolledBackStateConflict;

    /// <summary>Runs a writing stage of this dispatcher after locking the row of its target inventory.</summary>
    /// <remarks>
    /// The parallelism holds across all mappings and hosts of the target inventory, and the cleanup removes history
    /// only while no incident is open, which another unit of the target can open at the same time without sharing a
    /// row with it. Every writing unit of the target therefore starts with the same lock, before its first ordinary
    /// read, and decides on what the preceding unit committed. PostgreSQL and SQL Server can end the waiting unit
    /// instead. Every stage reads its state again and changes only the database, so the unit then runs again.
    /// </remarks>
    private Task<TResult> RunTargetMutationAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, CancellationToken, Task<TResult>> stage,
        CancellationToken cancellationToken
    ) => _writer.RunReplayableMutationAsync(
        scope,
        async (session, unitCancellationToken) =>
        {
            await ScimCoordinationLock
                .LockAsync(Context, [_targetLock], unitCancellationToken)
                .ConfigureAwait(false);

            return await stage(session, unitCancellationToken)
                .ConfigureAwait(false);
        },
        cancellationToken);

    private void Approve(
        ScimCreateSession session,
        ScimDeliveryMessage item
    )
    {
        item.Version = checked(item.Version + 1);
        var entry = Context.Entry(item);
        if (entry.Property(row => row.State)
                .OriginalValue
            != item.State
            || entry.Property(row => row.Attempts)
                .OriginalValue
            != item.Attempts
            || entry.Property(row => row.OutcomeReason)
                .OriginalValue
            != item.OutcomeReason)
        {
            ScimDeliveryTransitionRecord.Stage(
                Context,
                session,
                item,
                _clock.GetUtcNow()
                    .UtcTicks);
        }

        session.Approve(entry);
    }

    private bool WithinBudget(
        ScimDeliveryMessage item,
        long next
    ) => item.Attempts < _options.Attempts
        && (item.FirstAttempt is null || next < Add(item.FirstAttempt.Value, _options.Budget));

    private TimeSpan NextDelay(
        int attempts,
        TimeSpan? minimum
    )
    {
        var cap = Math.Min(
            _options.MaximumBackoff.Ticks,
            _options.Backoff.Ticks * Math.Pow(2, Math.Min(attempts - 1, 62)));

        var delay = TimeSpan.FromTicks(Math.Max(1L, (long)(cap * (0.5 + Random.Shared.NextDouble() * 0.5))));

        return minimum is { } shortest && shortest > delay
            ? shortest
            : delay;
    }

    private static long Add(
        long instant,
        TimeSpan interval
    ) => instant + Math.Min(DateTime.MaxValue.Ticks - instant, interval.Ticks);
}
