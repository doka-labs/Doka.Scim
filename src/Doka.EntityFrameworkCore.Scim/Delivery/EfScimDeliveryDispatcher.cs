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
    private readonly IScimTargetRecovery? _recovery;
    private readonly string _targetLock;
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
        IScimIncidentSink? notices = null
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
        _clock = clock;
        _options = options;
        _destination = profile.Destination;
        _targetLock = profile.TargetLock;
        _fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(options)));
        _pipeline = ScimIdentityReservation.KeyFor(_destination, profile.Mapping, profile.Kind);
    }

    /// <summary>Gets the recovery host of a repair, which runs only when a recovery host is configured.</summary>
    private IScimTargetRecovery Recovery => _recovery
        ?? throw new InvalidOperationException("Target repairs run only with a configured recovery host.");

    private TContext Context => _writer.Context;

    /// <inheritdoc />
    public async Task<ScimDeliveryProgress> DispatchAsync(
        CancellationToken cancellationToken
    )
    {
        var scope = new ScimProvisioningScope(_profile.Tenant, _profile.Source, "scim-delivery");
        await MaintainRecoveryAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        ClaimResult acquired;
        try
        {
            acquired = await RunTargetMutationAsync(
                    scope,
                    session => ClaimAsync(session, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException ex) when (ex.Status == ScimHttpStatusCodes.PreconditionFailed
            || ex is EfScimStore<TContext>.RolledBackStateConflict)
        {
            return ScimDeliveryProgress.ClaimLost;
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

        var fields = ScimJsonValues.Required<string[]>(claim.Fields);
        ScimTargetResult result;
        string? reason = null;
        if (claim.Operation.Generation != _profile.Generation)
        {
            reason = "mapping-generation";
        }
        else if (claim.CollectionKey != _profile.CollectionKey)
        {
            reason = "collection-evidence-unavailable";
        }
        else if (!await _receiver
            .IsAuthorizedAsync(claim.Operation, fields, cancellationToken)
            .ConfigureAwait(false))
        {
            reason = "authorization";
        }

        if (reason is not null)
        {
            result = new ScimTargetResult(ScimTargetOutcome.Permanent);
        }
        else
        {
            using var payload = JsonDocument.Parse(claim.Payload);
            using var activity = ScimTelemetry.StartContinuation("scim.delivery.deliver", claim.TraceParent);
            try
            {
                result = await _receiver
                    .DeliverAsync(claim.Operation, payload.RootElement, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                result = new ScimTargetResult(ScimTargetOutcome.Unknown);
            }
        }

        try
        {
            var progress = await RunTargetMutationAsync(
                    scope,
                    session => FinishAsync(session, claim, result, reason, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);

            if (progress == ScimDeliveryProgress.Blocked)
            {
                await SendNoticeAsync(scope, cancellationToken)
                    .ConfigureAwait(false);
            }

            return progress;
        }
        catch (ScimProtocolException ex) when (ex.Status == ScimHttpStatusCodes.PreconditionFailed
            || ex is EfScimStore<TContext>.RolledBackStateConflict)
        {
            return ScimDeliveryProgress.ClaimLost;
        }
    }

    /// <summary>Runs a writing stage of this dispatcher after locking the row of its target inventory.</summary>
    /// <remarks>
    /// The parallelism holds across all mappings and hosts of the target inventory, and the cleanup removes history
    /// only while no incident is open, which another unit of the target can open at the same time without sharing a
    /// row with it. Every writing unit of the target therefore starts with the same lock, before its first ordinary
    /// read, and decides on what the preceding unit committed.
    /// </remarks>
    private Task<TResult> RunTargetMutationAsync<TResult>(
        ScimProvisioningScope scope,
        Func<ScimCreateSession, Task<TResult>> stage,
        CancellationToken cancellationToken
    ) => _writer.RunMutationAsync(
        scope,
        async session =>
        {
            await ScimCoordinationLock
                .LockAsync(Context, [_targetLock], cancellationToken)
                .ConfigureAwait(false);

            return await stage(session)
                .ConfigureAwait(false);
        },
        null,
        cancellationToken);

    private async Task CleanAsync(
        ScimCreateSession session,
        long now,
        CancellationToken cancellationToken
    )
    {
        var historyCutoff = now - Math.Min(now, _options.HistoryRetention.Ticks);
        var payloadCutoff = now - Math.Min(now, _options.PayloadRetention.Ticks);
        var retiredHistory = now - Math.Min(now, _options.RetiredHistoryRetention.Ticks);
        var retiredPayload = now - Math.Min(now, _options.RetiredPayloadRetention.Ticks);
        var eligible = await Context
            .Set<ScimDeliveryMessage>()
            .AsTracking()
            .Where(row => row.Pipeline == _pipeline
                && ((row.State == ScimDeliveryState.Confirmed
                        && ((row.Payload != null && row.Finished <= payloadCutoff)
                            || (row.Payload == null && row.Finished <= historyCutoff)))
                    || ((row.State == ScimDeliveryState.Superseded || row.State == ScimDeliveryState.Cancelled)
                        && ((row.Payload != null && row.Finished <= retiredPayload)
                            || (row.Payload == null
                                && row.Finished <= retiredHistory
                                && !Context
                                    .Set<ScimRecoveryRecord>()
                                    .Any(repair => repair.Id == row.RecoveryId
                                        && repair.IncidentId != null
                                        && repair.Cleared == null))))))
            .OrderBy(row => row.Finished)
            .Take(64)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var item in eligible)
        {
            var retired = item.State != ScimDeliveryState.Confirmed;
            if (item.Finished
                <= (retired
                    ? retiredPayload
                    : payloadCutoff))
            {
                item.Payload = null;
            }

            var clearancePending = retired
                && await Context
                    .Set<ScimRecoveryRecord>()
                    .AnyAsync(
                        repair => repair.Id == item.RecoveryId && repair.IncidentId != null && repair.Cleared == null,
                        cancellationToken)
                    .ConfigureAwait(false);

            if (!clearancePending
                && item.Finished
                <= (retired
                    ? retiredHistory
                    : historyCutoff)
                && item.Payload is null)
            {
                var links = await Context
                    .Set<ScimDeliveryDependency>()
                    .Where(link => link.Message == item.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (var link in links)
                {
                    session.Approve(Context.Remove(link));
                }

                session.Approve(Context.Remove(item));
            }
            else
            {
                Approve(session, item);
            }
        }
    }

    private void Approve(
        ScimCreateSession session,
        ScimDeliveryMessage item
    )
    {
        item.Version = checked(item.Version + 1);
        session.Approve(Context.Entry(item));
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

        return minimum is not null && minimum > delay
            ? minimum.Value
            : delay;
    }

    private static long Add(
        long instant,
        TimeSpan interval
    ) => instant + Math.Min(DateTime.MaxValue.Ticks - instant, interval.Ticks);
}
