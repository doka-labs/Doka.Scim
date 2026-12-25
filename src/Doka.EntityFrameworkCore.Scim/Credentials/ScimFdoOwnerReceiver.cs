namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimFdoOwnerReceiver<TContext> : IScimTargetReceiver
    where TContext : DbContext
{
    private readonly IScimFdoOwner _owner;
    private readonly string _pipeline;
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
        _pipeline = ScimIdentityReservation.KeyFor(
            ScimDeliveryRoute
                .From(route.Profile)
                .DestinationKey(),
            route.Profile.Mapping,
            route.Profile.Type.Name);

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

        if (await FindObstacleAsync(transfer, operation, cancellationToken)
                .ConfigureAwait(false) is { } obstacle)
        {
            return Undeliverable(obstacle);
        }

        if (transfer.Envelope is not { } envelope)
        {
            return Undeliverable(ScimFdoTransferReasons.Missing);
        }

        var remaining = new DateTimeOffset(transfer.ExpiresTicks, TimeSpan.Zero) - _writer.Clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return Undeliverable(ScimFdoTransferReasons.Expired);
        }

        using var limit = new CancellationTokenSource(remaining, _writer.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        byte[] pem;
        try
        {
            pem = _protection.Unprotect(transfer.Binding(), envelope);
        }
        catch (CryptographicException)
        {
            return Undeliverable(ScimFdoTransferReasons.Unreadable);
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

    /// <summary>Returns why this transfer may not start now, or null when it may.</summary>
    private async Task<string?> FindObstacleAsync(
        ScimFdoTransferRecord transfer,
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    )
    {
        if (transfer.ErasureReason is not null)
        {
            return transfer.ErasureReason;
        }

        if (transfer.ExpiresTicks
            <= _writer.Clock.GetUtcNow()
                .UtcTicks)
        {
            return ScimFdoTransferReasons.Expired;
        }

        if (!await HoldsVoucherAsync(operation, cancellationToken)
            .ConfigureAwait(false))
        {
            return ScimFdoTransferReasons.Withdrawn;
        }

        return await _owner
            .IsAuthorizedAsync(operation, cancellationToken)
            .ConfigureAwait(false)
            ? null
            : ScimFdoTransferReasons.Unauthorized;
    }

    /// <summary>Reports a transfer that cannot reach the owner in this form; repeating it cannot help.</summary>
    private static ScimTargetResult Undeliverable(
        string reason
    ) => new(ScimTargetOutcome.Permanent) { Reason = reason };

    /// <summary>Checks that the device still holds the voucher assigned by this operation.</summary>
    private Task<bool> HoldsVoucherAsync(
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    )
    {
        var credentialKey = ScimIdentityReservation.KeyFor(
            ScimIdentityReservation.KeyFor(operation.Tenant, operation.Source, operation.ResourceId),
            ScimSchemaUris.FidoDeviceOnboard,
            ScimAttributeNames.FdoVoucher);

        return _writer
            .Context
            .Set<ScimDeviceCredentialRecord>()
            .AsNoTracking()
            .AnyAsync(
                row => row.CredentialKey == credentialKey && row.AssignmentId == operation.OperationId,
                cancellationToken);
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

        // WHY: The cleanup of another worker can change the same row. The import already happened, so the confirmation
        // runs again instead of leaving a proven outcome unknown.
        await _writer
            .RunReplayableMutationAsync(
                _system,
                (session, unitCancellationToken) => ConfirmTransferAsync(
                    session,
                    operationId,
                    receipt,
                    unitCancellationToken),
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
            .AsTracking()
            .SingleAsync(row => row.OperationId == operationId, cancellationToken)
            .ConfigureAwait(false);

        if (!current.ConfirmedTicks.HasValue)
        {
            current.ConfirmedTicks = _writer.Clock.GetUtcNow()
                .UtcTicks;

            current.EndedTicks = current.ConfirmedTicks;
            current.EvidenceId = receipt.EvidenceId.ToString("N");
            current.Erase(ScimFdoTransferReasons.Confirmed);
            current.Revision++;
            session.Approve(_writer.Context.Entry(current));
        }

        return true;
    }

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
