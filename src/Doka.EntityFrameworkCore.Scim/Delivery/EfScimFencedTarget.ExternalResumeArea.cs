namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimFencedTarget<TContext>
{
    internal bool CanManageResumption(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        string mapping,
        string resourceType
    ) => _projection.CanManageResumption(scope, target, mapping, resourceType);

    internal async Task<ScimTargetFenceRow?> GetFenceAsync(
        string stream,
        CancellationToken cancellationToken
    )
    {
        await using var target = await _contexts
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await target
            .Set<ScimTargetFenceRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == stream, cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<Guid?> GetManagementProofAsync(
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    )
    {
        if (operation.Management is not { } marker)
        {
            return null;
        }

        var stream = TargetKey(operation);
        var receipt = ScimIdentityReservation.KeyFor(stream, "message", operation.MessageId);
        await using var db = await _contexts
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await ScimStoreExecution
            .ReadAsync(
                db,
                ScimRowLocking.StoreIsolation(db),
                (Target: this, Db: db, Operation: operation, Marker: marker, Stream: stream, Receipt: receipt),
                static (read, readCancellationToken) => read.Target.ReadManagementProofAsync(
                    read.Db,
                    read.Operation,
                    read.Marker,
                    read.Stream,
                    read.Receipt,
                    readCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the management proof of the operation when fence, receipt and target still agree on it.</summary>
    private async Task<Guid?> ReadManagementProofAsync(
        TContext db,
        ScimTargetOperation operation,
        ScimTargetResumeMarker marker,
        string stream,
        string receipt,
        CancellationToken cancellationToken
    )
    {
        var fence = await db
            .Set<ScimTargetFenceRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == stream, cancellationToken)
            .ConfigureAwait(false);

        var proof = await db
            .Set<ScimTargetProofRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == receipt, cancellationToken)
            .ConfigureAwait(false);

        if (fence?.Incarnation != marker.Incarnation
            || fence.Sequence < operation.Sequence
            || proof?.Stream != stream
            || proof.Sequence != operation.Sequence
            || proof.Incarnation != marker.Incarnation
            || proof.ManagementMarker is null
            || JsonSerializer.Deserialize<ScimTargetResumeMarker>(proof.ManagementMarker) != marker)
        {
            return null;
        }

        var current = await _projection
            .VerifyAsync(db, operation, cancellationToken)
            .ConfigureAwait(false);

        return current is { Exists: true } && current.Management == marker && current.Incarnation == marker.Incarnation
            ? proof.Evidence
            : null;
    }
}
