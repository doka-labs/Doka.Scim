namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Fences late operations at the independent target database and atomically commits the application effects and
///     their proof.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class EfScimFencedTarget<TContext> : IScimTargetReceiver, IScimTargetRecovery
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _contexts;
    private readonly IScimFencedTargetProjection<TContext> _projection;

    /// <summary>Creates the receiver on the target database.</summary>
    /// <param name="contexts">Creates one context of the target database for each operation.</param>
    /// <param name="projection">Authorizes an operation and applies its values to the target model.</param>
    public EfScimFencedTarget(
        IDbContextFactory<TContext> contexts,
        IScimFencedTargetProjection<TContext> projection
    )
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(projection);
        _contexts = contexts;
        _projection = projection;
    }

    /// <inheritdoc />
    public bool CanRepeatUnknown => true;

    /// <inheritdoc />
    public async Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(fields);
        await using var target = await _contexts
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await _projection
            .IsAuthorizedAsync(target, operation, fields, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operation);
        var streamId = TargetKey(operation);
        var id = ScimIdentityReservation.KeyFor(streamId, "message", operation.MessageId);
        await using var db = await _contexts
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: The proof row makes the delivery idempotent: an attempt that starts again after a committed one reads
        // the proof and confirms instead of applying twice.
        return await ScimStoreExecution
            .RunAsync(
                db,
                (Target: this, Db: db, Operation: operation, Values: values, StreamId: streamId, Id: id),
                static (attempt, attemptCancellationToken) =>
                {
                    attempt.Db.ChangeTracker.Clear();

                    return attempt.Target.DeliverAttemptAsync(
                        attempt.Db,
                        attempt.Operation,
                        attempt.Values,
                        attempt.StreamId,
                        attempt.Id,
                        attemptCancellationToken);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Delivers the operation in one fenced transaction and records its proof.</summary>
    private async Task<ScimTargetResult> DeliverAttemptAsync(
        TContext db,
        ScimTargetOperation operation,
        JsonElement values,
        string streamId,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var transaction = await db
            .Database
            .BeginTransactionAsync(ScimRowLocking.StoreIsolation(db), cancellationToken)
            .ConfigureAwait(false);

        var fields = values
            .EnumerateObject()
            .Select(field => field.Name)
            .ToArray();

        if (!await _projection
            .IsAuthorizedAsync(db, operation, fields, cancellationToken)
            .ConfigureAwait(false))
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        if (await db
            .Set<ScimTargetProofRow>()
            .AnyAsync(
                row => row.Id == id && row.Stream == streamId && row.Sequence == operation.Sequence,
                cancellationToken)
            .ConfigureAwait(false))
        {
            return new ScimTargetResult(ScimTargetOutcome.Confirmed);
        }

        var stream = await FenceAsync(db, streamId, cancellationToken)
            .ConfigureAwait(false);

        if (stream.Sequence + 1 != operation.Sequence
            || !await _projection
                .CanApplyAsync(db, operation, cancellationToken)
                .ConfigureAwait(false))
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        await _projection
            .ApplyAsync(db, operation, values, cancellationToken)
            .ConfigureAwait(false);

        await db
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        var evidence = await _projection
            .VerifyAsync(db, operation, cancellationToken)
            .ConfigureAwait(false);

        if (evidence is null
            || evidence.Incarnation == Guid.Empty
            || evidence.AppliedResourceRevision != operation.ResourceRevision
            || (operation.Management is { } marker
                && (evidence.Management != marker || marker.Incarnation != evidence.Incarnation))
            || evidence.Exists == operation.Deleted
            || (stream.Incarnation != Guid.Empty && evidence.Incarnation != stream.Incarnation))
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        Record(db, stream, id, operation.Sequence, evidence);
        await db
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        await transaction
            .CommitAsync(cancellationToken)
            .ConfigureAwait(false);

        return new ScimTargetResult(ScimTargetOutcome.Confirmed);
    }

    private static async Task<ScimTargetFenceRow> FenceAsync(
        TContext db,
        string id,
        CancellationToken cancellationToken
    )
    {
        var row = await db
            .Set<ScimTargetFenceRow>()
            .AsTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            row = new ScimTargetFenceRow(id: id);
            db.Add(row);
        }

        return row;
    }

    private static ScimTargetProofRow Record(
        TContext db,
        ScimTargetFenceRow stream,
        string id,
        long sequence,
        ScimTargetEvidence proof
    )
    {
        stream.Incarnation = proof.Incarnation;
        stream.Sequence = sequence;
        var item = new ScimTargetProofRow(
            id: id,
            stream: stream.Id,
            sequence: sequence,
            incarnation: proof.Incarnation,
            evidence: Guid.NewGuid(),
            exists: proof.Exists)
        {
            Revision = proof.AppliedResourceRevision,
            ManagementMarker = proof.Management is null
                ? null
                : JsonSerializer.Serialize(proof.Management),
        };

        db.Add(item);

        return item;
    }

    private static string TargetKey(
        ScimTargetOperation operation
    )
    {
        var destination = ScimDeliveryProfile.DestinationKey(operation.Tenant, operation.Source, operation.Target);
        if (operation.AccountProjection)
        {
            destination = ScimIdentityReservation.KeyFor(destination, "account-projection", "destination");
        }

        var stream = ScimDeliveryProfile.StreamKey(
            destination,
            operation.Mapping,
            operation.ResourceType,
            operation.ResourceId);

        return operation.ContributionBaseSource is null
            ? stream
            : ScimIdentityReservation.KeyFor(stream, "private-contribution", operation.ContributionBaseSource);
    }
}
