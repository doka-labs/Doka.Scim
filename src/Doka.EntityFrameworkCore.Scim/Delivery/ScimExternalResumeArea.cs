namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Scopes an explicit set of management decisions to one release profile and an independently fenced
/// application database.</summary>
[PublicAPI]
public sealed class ScimExternalResumeArea<TStore, TTarget> : IScimRecoveryArea<TStore>
    where TStore : DbContext
    where TTarget : DbContext
{
    private readonly TimeProvider _clock;
    private readonly HashSet<string> _decisions;
    private readonly ScimDeliveryProfile _profile;
    private readonly IScimResumeProjectionSource<TStore> _source;
    private readonly EfScimFencedTarget<TTarget> _target;

    /// <summary>Registers authorized decisions and binds the recipient-side receipt investigator to this specific
    /// mapped target and source.</summary>
    public ScimExternalResumeArea(
        string area,
        ScimDeliveryProfile profile,
        IEnumerable<string> decisions,
        IScimResumeProjectionSource<TStore> source,
        EfScimFencedTarget<TTarget> target,
        TimeProvider clock
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(area);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(clock);
        Area = area;
        _profile = profile;
        _decisions = decisions.ToHashSet(StringComparer.Ordinal);
        _source = source;
        _target = target;
        _clock = clock;
    }

    /// <inheritdoc />
    public string Area { get; }

    /// <inheritdoc />
    public async Task<bool> CanManageAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);

        return scope.TenantId == _profile.Tenant
            && scope.SourceId == _profile.Source
            && target.Area == Area
            && target.Target == _profile.Target
            && target.Action == ScimResumeAction.ResumeManagement
            && _decisions.Contains(target.Decision)
            && _target.CanManageResumption(scope, target, _profile.Mapping, _profile.Type.Name)
            && await _source
                .CanManageAsync(scope, target, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<ScimResumeAnalysis> InspectAsync(
        TStore db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);

        return InspectCurrentAsync(db, scope, target, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ScimResumeAnalysis> InspectPendingAsync(
        TStore db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        ScimResumeResult pending,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(pending);

        return InspectCurrentAsync(db, scope, target, pending, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ScimResumeResult> ApplyAsync(
        TStore db,
        ScimProvisioningScope scope,
        Guid operationId,
        ScimResumeTarget target,
        ScimResumeAnalysis current,
        ScimResumeResult? pending,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(current);
        if (!await CanManageAsync(scope, target, cancellationToken)
                .ConfigureAwait(false)
            || !current.PriorEffectsFenced
            || current.Blockers.Count != 0
            || !Guid.TryParse(target.Incarnation, out var incarnation)
            || !Guid.TryParse(current.Incarnation, out var observed)
            || observed != incarnation)
        {
            return Blocked(operationId, target, current, "external-target-not-authorized");
        }

        var decision = DecisionKey(target);
        var id = ScimIdentityReservation.KeyFor(StreamId(target), operationId.ToString("N"), decision);
        var receipt = await db
            .Set<ScimManagedProjectionReceipt>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (receipt is not null)
        {
            return await ConfirmAsync(receipt, operationId, target, current, incarnation, cancellationToken)
                .ConfigureAwait(false);
        }

        if (pending is not null)
        {
            return Blocked(operationId, target, current, "projection-receipt-unavailable");
        }

        if (!await IsEarlierDeliveryFencedAsync(db, target, incarnation, cancellationToken)
            .ConfigureAwait(false))
        {
            return Blocked(operationId, target, current, "earlier-delivery-unfenced");
        }

        var projection = await _source
            .StageAsync(db, scope, target, current, cancellationToken)
            .ConfigureAwait(false);

        if (projection.DecisionRevision <= current.DecisionRevision
            || projection.TargetRevision < current.TargetRevision)
        {
            throw new InvalidOperationException("The named correction did not produce the required revision.");
        }

        var marker = new ScimTargetResumeMarker(
            operationId,
            decision,
            incarnation,
            projection.DecisionRevision,
            projection.TargetRevision);

        var staged = await StageCorrectionAsync(
                db,
                target.ObjectKey,
                operationId,
                projection,
                marker,
                cancellationToken)
            .ConfigureAwait(false);

        RecordReceipt(db, id, staged);

        return new ScimResumeResult(
            ScimResumeState.AwaitingProjection,
            operationId,
            target.Incarnation,
            projection.DecisionRevision,
            projection.TargetRevision,
            null);
    }

    /// <summary>Requires the target fence to sit on this incarnation at the last sequence already delivered on the
    /// stream.</summary>
    private async Task<bool> IsEarlierDeliveryFencedAsync(
        TStore db,
        ScimResumeTarget target,
        Guid incarnation,
        CancellationToken cancellationToken
    )
    {
        var streamId = StreamId(target);
        var prior = await db
            .Set<ScimDeliveryStreamRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == streamId, cancellationToken)
            .ConfigureAwait(false);

        var fence = await _target
            .GetFenceAsync(streamId, cancellationToken)
            .ConfigureAwait(false);

        return fence?.Incarnation == incarnation && prior is not null && fence.Sequence == prior.LastSequence;
    }

    private Task<ScimDeliveryMessage> StageCorrectionAsync(
        TStore db,
        string objectKey,
        Guid operationId,
        ScimResumeProjection projection,
        ScimTargetResumeMarker marker,
        CancellationToken cancellationToken
    )
    {
        var approved = _profile.Project(projection.OwnedResource);

        return ScimDeliveryRoute
            .From(_profile)
            .StageAsync(
                db,
                objectKey,
                null,
                operationId.ToString("N"),
                false,
                ScimDeliveryCause.None,
                null,
                approved,
                _clock.GetUtcNow()
                    .UtcTicks,
                _profile.Classify(default, approved, false),
                [],
                _profile.Dependencies,
                marker,
                cancellationToken);
    }

    /// <summary>Reports the management proof of an already staged correction while its revisions are
    /// unchanged.</summary>
    private async Task<ScimResumeResult> ConfirmAsync(
        ScimManagedProjectionReceipt receipt,
        Guid operationId,
        ScimResumeTarget target,
        ScimResumeAnalysis current,
        Guid incarnation,
        CancellationToken cancellationToken
    )
    {
        var operation = ScimJsonValues.Required<ScimTargetOperation>(receipt.Operation);
        var expected = operation.Management
            ?? throw new InvalidOperationException("A management receipt carries its resume marker.");

        if (expected.OperationId != operationId
            || expected.Incarnation != incarnation
            || expected.DecisionKey != DecisionKey(target)
            || current.DecisionRevision != expected.DecisionRevision
            || current.TargetRevision != expected.TargetRevision)
        {
            return Blocked(operationId, target, current, "management-revision-changed");
        }

        var proof = await _target
            .GetManagementProofAsync(operation, cancellationToken)
            .ConfigureAwait(false);

        return new ScimResumeResult(
            proof.HasValue
                ? ScimResumeState.Confirmed
                : ScimResumeState.AwaitingProjection,
            operationId,
            target.Incarnation,
            expected.DecisionRevision,
            expected.TargetRevision,
            proof);
    }

    private static ScimResumeResult Blocked(
        Guid operationId,
        ScimResumeTarget target,
        ScimResumeAnalysis current,
        string code
    ) => new(
        ScimResumeState.Blocked,
        operationId,
        target.Incarnation,
        current.DecisionRevision,
        current.TargetRevision,
        null,
        code);

    private static void RecordReceipt(
        TStore db,
        string id,
        ScimDeliveryMessage staged
    ) => db
        .GetService<ScimCreateSession>()
        .Approve(
            db.Add(new ScimManagedProjectionReceipt(id: id, operation: JsonSerializer.Serialize(staged.Operation()))));

    private async Task<ScimResumeAnalysis> InspectCurrentAsync(
        TStore db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        ScimResumeResult? pending,
        CancellationToken cancellationToken
    )
    {
        if (!await CanManageAsync(scope, target, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Management target unavailable.");
        }

        var current = await _source
            .InspectAsync(db, scope, target, cancellationToken)
            .ConfigureAwait(false);

        var streamId = StreamId(target);
        var stream = await db
            .Set<ScimDeliveryStreamRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == streamId, cancellationToken)
            .ConfigureAwait(false);

        var evidence = await _target
            .GetFenceAsync(streamId, cancellationToken)
            .ConfigureAwait(false);

        if (!Guid.TryParse(current.Incarnation, out var incarnation)
            || evidence?.Incarnation != incarnation)
        {
            return current with
            {
                PriorEffectsFenced = false,
                Blockers = [.. current.Blockers, "recipient-incarnation-unproved"],
            };
        }

        var safeSequence = evidence.Sequence;
        if (stream is not null
            && safeSequence < stream.LastSequence)
        {
            // WHY: The one new resume message may still be pending; all preceding effects must already have been
            // fenced.
            var tail = await db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .Where(job => job.Stream == streamId && job.Sequence == stream.LastSequence)
                .Select(job => job.ManagementMarker)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            var expected = pending is null
                ? null
                : new ScimTargetResumeMarker(
                    pending.OperationId,
                    DecisionKey(target),
                    incarnation,
                    pending.DecisionRevision,
                    pending.TargetRevision);

            if (safeSequence + 1 != stream.LastSequence
                || tail is null
                || expected is null
                || JsonSerializer.Deserialize<ScimTargetResumeMarker>(tail) != expected)
            {
                return current with
                {
                    PriorEffectsFenced = false,
                    Blockers = [.. current.Blockers, "earlier-delivery-unfenced"],
                };
            }
        }

        return current;
    }

    private string DecisionKey(
        ScimResumeTarget target
    ) => ScimIdentityReservation.KeyFor(Area, target.Decision, target.Configuration);

    private string StreamId(
        ScimResumeTarget target
    ) => ScimDeliveryProfile.StreamKey(
        ScimDeliveryProfile.DestinationKey(_profile.Tenant, _profile.Source, _profile.Target),
        _profile.Mapping,
        _profile.Type.Name,
        target.ObjectKey);
}
