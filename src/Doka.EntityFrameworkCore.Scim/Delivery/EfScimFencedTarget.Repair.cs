namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimFencedTarget<TContext>
{
    /// <inheritdoc />
    public async Task<bool> IsAuthorizedAsync(
        ScimRepairRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var target = await _contexts
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await _projection
            .AuthorizeRepairAsync(target, request, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public bool CanManage(
        ScimProvisioningScope administrator,
        ScimTargetOperation affected
    )
    {
        ArgumentNullException.ThrowIfNull(administrator);
        ArgumentNullException.ThrowIfNull(affected);

        return _projection.CanManage(administrator, affected);
    }

    /// <inheritdoc />
    public async Task<ScimRepairProof?> RepairAsync(
        ScimRepairRequest request,
        IReadOnlyList<ScimRepairItem> inputs,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(inputs);
        var streamId = TargetKey(request.First);
        if (streamId != TargetKey(request.Last)
            || request.Last.Sequence < request.First.Sequence)
        {
            return null;
        }

        var id = RepairProofId(streamId, request);
        await using var db = await _contexts
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: The repair proof row makes the repair idempotent: an attempt that starts again after a committed one
        // finds the proof and returns it instead of applying the repair twice.
        return await ScimStoreExecution
            .RunAsync(
                db,
                (Target: this, Db: db, Request: request, Inputs: inputs, StreamId: streamId, Id: id),
                static (attempt, attemptCancellationToken) =>
                {
                    attempt.Db.ChangeTracker.Clear();

                    return attempt.Target.RepairAttemptAsync(
                        attempt.Db,
                        attempt.Request,
                        attempt.Inputs,
                        attempt.StreamId,
                        attempt.Id,
                        attemptCancellationToken);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Applies or finds the repair in one fenced transaction and returns its proof.</summary>
    private async Task<ScimRepairProof?> RepairAttemptAsync(
        TContext db,
        ScimRepairRequest request,
        IReadOnlyList<ScimRepairItem> inputs,
        string streamId,
        string id,
        CancellationToken cancellationToken
    )
    {
        var sequence = request.Last.Sequence;
        await using var transaction = await db
            .Database
            .BeginTransactionAsync(ScimRowLocking.StoreIsolation(db), cancellationToken)
            .ConfigureAwait(false);

        if (!await _projection
            .AuthorizeRepairAsync(db, request, cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        var stream = await FenceAsync(db, streamId, cancellationToken)
            .ConfigureAwait(false);

        if (stream.Sequence < request.First.Sequence - 1
            || stream.Sequence > sequence)
        {
            return null;
        }

        var proof = await db
            .Set<ScimTargetProofRow>()
            .SingleOrDefaultAsync(row => row.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (proof is null)
        {
            var repair = new FencedRepair(db, request, inputs, stream, streamId);
            proof = await ApplyRepairAsync(repair, id, cancellationToken)
                .ConfigureAwait(false);

            if (proof is null)
            {
                return null;
            }

            await transaction
                .CommitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        else if (!await IsProofCurrentAsync(db, request, proof, cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        return new ScimRepairProof(
            request.RecoveryId,
            sequence,
            request.PolicyRevision,
            proof.Incarnation,
            proof.Evidence,
            request.Requested,
            proof.Revision,
            proof.Exists);
    }

    /// <summary>Applies a repair not yet proven inside the fenced transaction, verifies the target and records the
    /// proof; returns null when the inputs or the resulting target state do not match the request.</summary>
    private async Task<ScimTargetProofRow?> ApplyRepairAsync(
        FencedRepair repair,
        string id,
        CancellationToken cancellationToken
    )
    {
        var (db, request, inputs, stream, _) = repair;
        if (!await InputsMatchAsync(repair, cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        if (request.Requested == ScimRepairMethod.Redeliver)
        {
            if (!await RedeliverAsync(repair, cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }
        }
        else
        {
            await _projection
                .RepairAsync(db, request, inputs, cancellationToken)
                .ConfigureAwait(false);

            await db
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var verified = await _projection
            .VerifyRepairAsync(db, request, cancellationToken)
            .ConfigureAwait(false);

        if (verified is null
            || !Plausible(request, verified)
            || (stream.Incarnation != Guid.Empty && stream.Incarnation != verified.Incarnation))
        {
            return null;
        }

        var proof = Record(db, stream, id, request.Last.Sequence, verified);
        await db
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        return proof;
    }

    /// <summary>Requires one input per requested sequence, in order and on this stream, each released for the
    /// requested repair method.</summary>
    private async Task<bool> InputsMatchAsync(
        FencedRepair repair,
        CancellationToken cancellationToken
    )
    {
        var (db, request, inputs, _, streamId) = repair;
        if (inputs.Count != request.Last.Sequence - request.First.Sequence + 1)
        {
            return false;
        }

        var expected = request.First.Sequence;

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var position = 0; position < inputs.Count; position++)
        {
            var input = inputs[position];
            if (TargetKey(input.Operation) != streamId
                || input.Operation.Sequence != expected++
                || (request.Requested == ScimRepairMethod.Redeliver
                    && (input.Values.ValueKind != JsonValueKind.Object
                        || !await _projection
                            .IsAuthorizedAsync(
                                db,
                                input.Operation,
                                input
                                    .Values
                                    .EnumerateObject()
                                    .Select(field => field.Name)
                                    .ToArray(),
                                cancellationToken)
                            .ConfigureAwait(false)))
                || (request.Requested != ScimRepairMethod.Redeliver
                    && (input.Values.ValueKind != JsonValueKind.Undefined || input.Operation.Management is not null)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Redelivers each input past the fenced sequence one at a time and records its receipt; an input the
    /// stream already passed must carry its original receipt.</summary>
    private async Task<bool> RedeliverAsync(
        FencedRepair repair,
        CancellationToken cancellationToken
    )
    {
        var (db, request, inputs, stream, streamId) = repair;

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            if (input.Operation.Sequence <= stream.Sequence)
            {
                var oldReceipt = ScimIdentityReservation.KeyFor(streamId, "message", input.Operation.MessageId);
                if (!await db
                    .Set<ScimTargetProofRow>()
                    .AnyAsync(
                        row => row.Id == oldReceipt && row.Sequence == input.Operation.Sequence,
                        cancellationToken)
                    .ConfigureAwait(false))
                {
                    return false;
                }

                continue;
            }

            var one = request with
            {
                First = input.Operation,
                Last = input.Operation,
            };

            await _projection
                .RepairAsync(db, one, [input], cancellationToken)
                .ConfigureAwait(false);

            await db
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);

            var applied = await _projection
                .VerifyRepairAsync(db, one, cancellationToken)
                .ConfigureAwait(false);

            if (applied is null
                || !Plausible(one, applied)
                || (stream.Incarnation != Guid.Empty && applied.Incarnation != stream.Incarnation))
            {
                return false;
            }

            var itemReceipt = ScimIdentityReservation.KeyFor(streamId, "message", input.Operation.MessageId);
            Record(db, stream, itemReceipt, input.Operation.Sequence, applied);
        }

        return true;
    }

    private async Task<bool> IsProofCurrentAsync(
        TContext db,
        ScimRepairRequest request,
        ScimTargetProofRow proof,
        CancellationToken cancellationToken
    )
    {
        var current = await _projection
            .VerifyRepairAsync(db, request, cancellationToken)
            .ConfigureAwait(false);

        return current is not null
            && current.Incarnation == proof.Incarnation
            && current.Exists == proof.Exists
            && current.AppliedResourceRevision == proof.Revision;
    }

    private static string RepairProofId(
        string streamId,
        ScimRepairRequest request
    ) => ScimIdentityReservation.KeyFor(
        streamId,
        request.RecoveryId,
        ScimIdentityReservation.KeyFor(
            request.PolicyRevision,
            request.Requested.ToString(),
            FormattableString.Invariant($"{request.CurrentGeneration}/{request.Last.Sequence}")));

    private static bool Plausible(
        ScimRepairRequest request,
        ScimTargetEvidence? evidence
    ) => evidence is not null
        && evidence.Incarnation != Guid.Empty
        && evidence.AppliedResourceRevision is not < 0
        && (request.Last.ResourceRevision is null
            ? evidence.AppliedResourceRevision is null
            : evidence.AppliedResourceRevision <= request.Last.ResourceRevision
            || evidence.AppliedResourceRevision is null)
        && (request.Requested != ScimRepairMethod.Redeliver
            || (evidence.AppliedResourceRevision == request.Last.ResourceRevision
                && evidence.Exists != request.Last.Deleted
                && (request.Last.Management is not { } marker
                    || (evidence.Management == marker && marker.Incarnation == evidence.Incarnation))));

    /// <summary>One repair request applied inside its fenced target transaction.</summary>
    private readonly record struct FencedRepair(
        TContext Db,
        ScimRepairRequest Request,
        IReadOnlyList<ScimRepairItem> Inputs,
        ScimTargetFenceRow Stream,
        string StreamId
    );
}
