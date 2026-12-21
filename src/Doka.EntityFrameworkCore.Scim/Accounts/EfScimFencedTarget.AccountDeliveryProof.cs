namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimFencedTarget<TContext> : IScimAccountDeliveryProof
{
    /// <inheritdoc />
    public async Task<long?> ObserveFenceAsync(
        string stream,
        ScimAccountIdentity identity,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(identity);
        if (!Guid.TryParse(identity.Incarnation, out var incarnation))
        {
            return null;
        }

        var fence = await GetFenceAsync(stream, cancellationToken)
            .ConfigureAwait(false);

        return fence?.Incarnation == incarnation
            ? fence.Sequence
            : null;
    }

    /// <inheritdoc />
    public async Task<Guid?> ConfirmEffectAsync(
        ScimTargetOperation operation,
        string incarnation,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(incarnation);
        if (!operation.AccountProjection
            || !Guid.TryParse(incarnation, out var expected))
        {
            return null;
        }

        var stream = TargetKey(operation);
        var receiptKey = ScimIdentityReservation.KeyFor(stream, "message", operation.MessageId);
        await using var target = await _contexts
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await ScimStoreExecution
            .ReadAsync(
                target,
                ScimRowLocking.StoreIsolation(target),
                (Owner: this, Db: target, Operation: operation, Expected: expected, Stream: stream, Key: receiptKey),
                static (read, readCancellationToken) => read.Owner.ReadEffectProofAsync(
                    read.Db,
                    read.Operation,
                    read.Expected,
                    read.Stream,
                    read.Key,
                    readCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the effect proof of the operation when fence, receipt and target still agree on it.</summary>
    private async Task<Guid?> ReadEffectProofAsync(
        TContext target,
        ScimTargetOperation operation,
        Guid expected,
        string stream,
        string receiptKey,
        CancellationToken cancellationToken
    )
    {
        var fence = await target
            .Set<ScimTargetFenceRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == stream, cancellationToken)
            .ConfigureAwait(false);

        var receipt = await target
            .Set<ScimTargetProofRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == receiptKey, cancellationToken)
            .ConfigureAwait(false);

        if (fence?.Incarnation != expected
            || fence.Sequence != operation.Sequence
            || receipt?.Incarnation != expected
            || receipt.Stream != stream
            || receipt.Sequence != operation.Sequence
            || receipt.Revision != operation.ResourceRevision
            || !receipt.Exists)
        {
            return null;
        }

        var actual = await _projection
            .VerifyAsync(target, operation, cancellationToken)
            .ConfigureAwait(false);

        return actual?.Incarnation == expected
            && actual.Exists
            && actual.AppliedResourceRevision == operation.ResourceRevision
                ? receipt.Evidence
                : null;
    }
}
