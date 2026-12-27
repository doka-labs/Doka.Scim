namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimFdoDeliveryLab
{
    internal const string NextVoucher = "-----BEGIN OWNERSHIP VOUCHER-----\nBwgJCgsM\n-----END OWNERSHIP VOUCHER-----";

    private static ScimProvisioningScope Administrator => new(Scope.TenantId, Scope.SourceId, "operator");

    /// <summary>Creates the device and lets the owner answer the first import with an unknown outcome.</summary>
    internal async Task ArrangeUnknownAsync()
    {
        await ArrangeCreatedAsync();
        DeliveryOwner.Outcome = ScimTargetOutcome.Unknown;
        var progress = await DispatchAsync();
        DeliveryOwner.Outcome = ScimTargetOutcome.Confirmed;
        if (progress != ScimDeliveryProgress.Retrying)
        {
            throw new InvalidOperationException("The unknown import ended with " + progress + ".");
        }
    }

    /// <summary>Lets the owner answer the import with an unknown outcome and the voucher copy expire.</summary>
    internal async Task ArrangeUnknownImportExpiredAsync()
    {
        DeliveryOwner.Outcome = ScimTargetOutcome.Unknown;
        await DispatchAsync();
        DeliveryOwner.Outcome = ScimTargetOutcome.Confirmed;
        ArrangeExpired();
        if (await DispatchAsync() != ScimDeliveryProgress.Blocked)
        {
            throw new InvalidOperationException("The expired transfer was not blocked.");
        }
    }

    /// <summary>Creates the device and ends its message with an unknown import that must not be repeated.</summary>
    internal async Task ArrangeUnknownWithoutRepeatAsync()
    {
        await ArrangeCreatedAsync();
        DeliveryOwner.CanRepeatUnknown = false;
        DeliveryOwner.Outcome = ScimTargetOutcome.Unknown;
        await DispatchAsync();
    }

    /// <summary>Lets the deadline of the voucher copy pass.</summary>
    internal void ArrangeExpired() => Settings.Clock.Advance(
        Route(Settings)
            .TransferLifetime
        + TimeSpan.FromMinutes(1));

    internal async Task ReplaceVoucherAsync(
        ScimResourceSnapshot created,
        bool second = false
    )
    {
        await using var replace = _host.CreateAsyncScope();
        await replace
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .ReplaceAsync(
                Scope,
                TypeOf(second),
                IdOf(created),
                Body(NextVoucher, TypeOf(second)),
                null,
                _cancellationToken);
    }

    internal async Task DeleteAsync(
        ScimResourceSnapshot created
    )
    {
        await using var delete = _host.CreateAsyncScope();
        await delete
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .DeleteAsync(Scope, Type, IdOf(created), null, _cancellationToken);
    }

    /// <summary>Resolves the unknown import through the delivery administration, with proof of its effect.</summary>
    internal async Task ArrangeReconciledAsync()
    {
        var message = await ReadSingleAsync<ScimDeliveryMessage>(row => row.State == ScimDeliveryState.Unknown);
        await using var reconcile = _host.CreateAsyncScope();
        var resolved = await AdministrationDispatcher(reconcile.ServiceProvider)
            .ReconcileAppliedAsync(
                Administrator,
                message.Id,
                new Administration(DeliveryOwner.Proof),
                _cancellationToken);

        if (!resolved)
        {
            throw new InvalidOperationException("The unknown import was not reconciled.");
        }
    }

    private EfScimDeliveryDispatcher<Host> AdministrationDispatcher(
        IServiceProvider services
    ) => new(
        services.GetRequiredService<EfScimStore<Host>>(),
        Route(Settings)
            .Profile,
        new NoReceiver(),
        Settings.Clock,
        Settings.Delivery);

    /// <summary>Takes the copy out of the only transfer and records no reason, as a partial restore does.</summary>
    internal async Task ArrangeCopyGoneAsync()
    {
        await using var change = _host.CreateAsyncScope();
        var rows = await change
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimFdoTransferRecord>()
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Envelope, (byte[]?)null), _cancellationToken);

        if (rows != 1)
        {
            throw new InvalidOperationException("The case expects exactly one transfer.");
        }
    }

    /// <summary>Takes the route from the only transfer, as a migration leaves one it cannot assign.</summary>
    internal async Task ArrangeUnassignedAsync()
    {
        await using var change = _host.CreateAsyncScope();
        var rows = await change
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimFdoTransferRecord>()
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Pipeline, (string?)null), _cancellationToken);

        if (rows != 1)
        {
            throw new InvalidOperationException("The case expects exactly one transfer.");
        }
    }

    /// <summary>Records the end that a recovery gives a message, without running a recovery.</summary>
    internal async Task ArrangeMessageStateAsync(
        ScimDeliveryState state
    )
    {
        var finished = Settings.Clock.GetUtcNow()
            .UtcTicks;

        await using var change = _host.CreateAsyncScope();
        var rows = await change
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimDeliveryMessage>()
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.State, state)
                    .SetProperty(row => row.Finished, finished),
                _cancellationToken);

        if (rows != 1)
        {
            throw new InvalidOperationException("The case expects exactly one delivery message.");
        }
    }

    internal async Task<ScimDeliveryMessage> ReadMessageAsync(
        string id
    )
    {
        await using var check = _host.CreateAsyncScope();

        return await check
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == id, _cancellationToken);
    }

    internal Task<ScimFdoTransferRecord> ReadTransferAsync(
        ScimResourceSnapshot created
    ) => ReadSingleAsync<ScimFdoTransferRecord>(row => row.ResourceId == IdOf(created));

    internal Task<ScimDeliveryMessage> ReadMessageAsync(
        ScimResourceSnapshot created
    ) => ReadSingleAsync<ScimDeliveryMessage>(row => row.ResourceId == IdOf(created));

    internal async Task<IReadOnlyList<ScimFdoTransferRecord>> ReadTransfersAsync()
    {
        await using var check = _host.CreateAsyncScope();

        return await check
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimFdoTransferRecord>()
            .AsNoTracking()
            .OrderBy(row => row.AcceptedTicks)
            .ToListAsync(_cancellationToken);
    }

    private static ScimFdoOwnerRoute Route(
        ScimFdoLabSettings settings
    ) => new(
        Scope.TenantId,
        Scope.SourceId,
        "fdo-owner",
        "voucher",
        settings.Generation,
        settings.Lifetime,
        settings.Retention);

    private static IEnumerable<ScimFdoOwnerRoute> Routes(
        ScimFdoLabSettings settings
    )
    {
        yield return Route(settings);

        if (settings.Second is { } second)
        {
            yield return ScimFdoOwnerRoute.ForCollection(
                second.Type,
                Scope.TenantId,
                Scope.SourceId,
                "fdo-owner",
                "voucher",
                2,
                second.Lifetime,
                second.Retention);
        }
    }

    private ScimResourceTypeDefinition TypeOf(
        bool second
    ) => second
        ? Settings.Second?.Type ?? throw new InvalidOperationException("The case registers no second collection.")
        : Type;

    private static string IdOf(
        ScimResourceSnapshot created
    ) => created
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The device has no id.");

    private static ScimResourceInput Body(
        string voucher,
        ScimResourceTypeDefinition type
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { type.BaseSchema.Id, Fdo },
                ["active"] = true,
                [Fdo] = new { fdoVoucher = voucher },
            }),
        type);

    /// <summary>
    ///     An owner that is asked to repair its blocked transfers; it records the requests and proves none.
    /// </summary>
    internal sealed class RecoveringOwner : Owner, IScimTargetRecovery
    {
        private readonly List<ScimRepairRequest> _repairs = [];

        internal IReadOnlyList<ScimRepairRequest> Repairs => _repairs;

        public Task<bool> IsAuthorizedAsync(
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task<ScimRepairProof?> RepairAsync(
            ScimRepairRequest request,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        )
        {
            _repairs.Add(request);

            return Task.FromResult<ScimRepairProof?>(null);
        }

        public bool CanManage(
            ScimProvisioningScope administrator,
            ScimTargetOperation affected
        ) => false;
    }

    /// <summary>A receiver for administration only; it must never see a delivery.</summary>
    private sealed class NoReceiver : IScimTargetReceiver
    {
        public bool CanRepeatUnknown => false;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Administration must not deliver.");

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Administration must not deliver.");
    }

    private sealed class Administration : IScimTargetAdministration
    {
        private readonly Guid _proof;

        internal Administration(
            Guid proof
        )
        {
            _proof = proof;
        }

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => true;

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimTargetStreamKey stream
        ) => true;

        public bool CanReconcile(
            ScimProvisioningScope administrator,
            ScimTargetOperation operation
        ) => true;

        public Task<ScimVerifiedTargetEffect?> VerifyAppliedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimVerifiedTargetEffect?>(
            new ScimVerifiedTargetEffect(operation.MessageId, operation.Sequence, _proof));
    }
}
