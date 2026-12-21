namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimFdoOwnerReceiver<TContext> : IScimTargetReceiver
    where TContext : DbContext
{
    private readonly IScimFdoOwner _owner;
    private readonly IScimFdoTransferProtection _protection;
    private readonly ScimFdoOwnerRoute _route;
    private readonly ScimProvisioningScope _system;

    private readonly EfScimStore<TContext> _writer;

    public ScimFdoOwnerReceiver(
        EfScimStore<TContext> writer,
        IScimFdoOwner owner,
        IScimFdoTransferProtection protection,
        ScimFdoOwnerRoute route
    )
    {
        _writer = writer;
        _owner = owner;
        _protection = protection;
        _route = route;
        _system = new ScimProvisioningScope(route.Profile.Tenant, route.Profile.Source, "scim-fdo-delivery");
    }

    public bool CanRepeatUnknown => _owner.CanRepeatUnknown;

    public Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    ) => !Matches(operation) || fields.Count != 0
        ? Task.FromResult(false)
        : _owner.IsAuthorizedAsync(operation, cancellationToken);

    public async Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    )
    {
        if (!Matches(operation)
            || values.ValueKind != JsonValueKind.Object
            || values
                .EnumerateObject()
                .Any())
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        var transfer = await _writer
            .Context
            .Set<ScimFdoTransferRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.OperationId == operation.OperationId, cancellationToken)
            .ConfigureAwait(false);

        if (!IsTransferFor(transfer, operation))
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        if (transfer.ConfirmedTicks.HasValue)
        {
            return new ScimTargetResult(ScimTargetOutcome.Confirmed);
        }

        var now = _writer.Clock.GetUtcNow();
        if (transfer.Envelope is null
            || transfer.ExpiresTicks <= now.UtcTicks)
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        if (!await IsAuthorizedVoucherAsync(operation, cancellationToken)
            .ConfigureAwait(false))
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        var remaining = new DateTimeOffset(transfer.ExpiresTicks, TimeSpan.Zero) - _writer.Clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        using var limit = new CancellationTokenSource(remaining, _writer.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        byte[] pem;
        try
        {
            pem = _protection.Unprotect(transfer.Binding(), transfer.Envelope);
        }
        catch (CryptographicException)
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        ScimFdoOwnerResult outcome;
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            outcome = await _owner
                .ImportAsync(operation, pem, linked.Token)
                .ConfigureAwait(false);
        }

        // WHY: An owner failure before cancellation leaves the import outcome unknown for recovery; the exception is
        // discarded because it can carry voucher material.
        catch when (!cancellationToken.IsCancellationRequested)
        {
            return new ScimTargetResult(ScimTargetOutcome.Unknown);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pem);
        }

        return await ConfirmAsync(operation, transfer.OperationId, outcome, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Requires the voucher credential assigned by this operation and the owner's current
    /// authorization.</summary>
    private async Task<bool> IsAuthorizedVoucherAsync(
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    )
    {
        var credentialKey = ScimIdentityReservation.KeyFor(
            ScimIdentityReservation.KeyFor(operation.Tenant, operation.Source, operation.ResourceId),
            ScimSchemaUris.FidoDeviceOnboard,
            ScimAttributeNames.FdoVoucher);

        return await _writer
                .Context
                .Set<ScimDeviceCredentialRecord>()
                .AsNoTracking()
                .AnyAsync(
                    row => row.CredentialKey == credentialKey && row.AssignmentId == operation.OperationId,
                    cancellationToken)
                .ConfigureAwait(false)
            && await _owner
                .IsAuthorizedAsync(operation, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Records a confirmed import whose receipt matches the delivered message; any other outcome is
    /// returned unchanged or as unknown.</summary>
    private async Task<ScimTargetResult> ConfirmAsync(
        ScimTargetOperation operation,
        string operationId,
        ScimFdoOwnerResult outcome,
        CancellationToken cancellationToken
    )
    {
        if (outcome.Outcome != ScimTargetOutcome.Confirmed)
        {
            return new ScimTargetResult(outcome.Outcome, outcome.RetryAfter);
        }

        if (outcome.Receipt is not { } receipt
            || receipt.MessageId != operation.MessageId
            || receipt.Sequence != operation.Sequence
            || receipt.EvidenceId == Guid.Empty)
        {
            return new ScimTargetResult(ScimTargetOutcome.Unknown);
        }

        await _writer
            .RunMutationAsync(
                _system,
                session => ConfirmTransferAsync(session, operationId, receipt, cancellationToken),
                null,
                cancellationToken)
            .ConfigureAwait(false);

        return new ScimTargetResult(ScimTargetOutcome.Confirmed);
    }

    private static bool IsTransferFor(
        [NotNullWhen(true)] ScimFdoTransferRecord? transfer,
        ScimTargetOperation operation
    ) => transfer is not null
        && transfer.Owner == operation.Target
        && transfer.ResourceId == operation.ResourceId
        && transfer.Tenant == operation.Tenant
        && transfer.Source == operation.Source
        && transfer.Generation == operation.Generation
        && transfer.Mapping == operation.Mapping;

    private async Task<bool> ConfirmTransferAsync(
        ScimCreateSession session,
        string operationId,
        ScimVerifiedTargetEffect receipt,
        CancellationToken cancellationToken
    )
    {
        var current = await _writer
            .Context
            .Set<ScimFdoTransferRecord>()
            .SingleAsync(row => row.OperationId == operationId, cancellationToken)
            .ConfigureAwait(false);

        if (!current.ConfirmedTicks.HasValue)
        {
            current.ConfirmedTicks = _writer.Clock.GetUtcNow()
                .UtcTicks;

            current.EvidenceId = receipt.EvidenceId.ToString("N");
            current.Envelope = null;
            current.Revision++;
            session.Approve(_writer.Context.Entry(current));
        }

        return true;
    }

    internal Task<bool> CleanAsync(
        CancellationToken cancellationToken
    ) => _writer.RunMutationAsync(
        _system,
        async session =>
        {
            var now = _writer.Clock.GetUtcNow();
            var cutoff = now.Subtract(_route.CompletedRetention)
                .UtcTicks;

            var entries = _writer
                .Context
                .Set<ScimFdoTransferRecord>()
                .Where(row => row.Tenant == _route.Profile.Tenant
                    && row.Source == _route.Profile.Source
                    && row.Owner == _route.Profile.Target
                    && row.Mapping == _route.Profile.Mapping);

            var expired = await entries
                .Where(row => row.Envelope != null && row.ExpiresTicks <= now.UtcTicks)
                .OrderBy(row => row.ExpiresTicks)
                .Take(100)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var row in expired)
            {
                row.Envelope = null;
                row.Revision++;
                session.Approve(_writer.Context.Entry(row));
            }

            // WHY: Retain cross-operation evidence while an outbox message can still need it after crash recovery.
            var obsolete = await entries
                .Where(row => row.ConfirmedTicks <= cutoff
                    && !_writer
                        .Context
                        .Set<ScimDeliveryMessage>()
                        .Any(msg => msg.OperationId == row.OperationId && msg.State != ScimDeliveryState.Confirmed))
                .OrderBy(row => row.ConfirmedTicks)
                .Take(100)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var row in obsolete)
            {
                session.Approve(_writer.Context.Remove(row));
            }

            return true;
        },
        null,
        cancellationToken);

    private bool Matches(
        ScimTargetOperation op
    ) => op.Tenant == _route.Profile.Tenant
        && op.Source == _route.Profile.Source
        && op.Target == _route.Profile.Target
        && op.Mapping == _route.Profile.Mapping
        && op.Generation == _route.Profile.Generation
        && op.ResourceType == _route.Profile.Type.Name
        && !op.Deleted;
}
