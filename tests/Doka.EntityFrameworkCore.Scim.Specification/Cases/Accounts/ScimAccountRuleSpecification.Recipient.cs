using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    private Task<AccountLine> StartAsync(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path = ScimAccountPath.SameContext
    ) => AccountLine.StartAsync(Server, databaseLevel, efLevel, path);

    /// <summary>A clock the case moves itself.</summary>
    private sealed class LineClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(
            2026,
            1,
            1,
            0,
            0,
            0,
            TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Records what a worker delivers, and can lose the answer of the next deliveries.</summary>
    private sealed class RecordingReceiver : IScimTargetReceiver, IScimTargetRecovery, IScimAccountDeliveryProof
    {
        private readonly EfScimFencedTarget<RecipientDb> _target;

        public RecordingReceiver(
            EfScimFencedTarget<RecipientDb> target
        )
        {
            _target = target;
        }

        internal List<(ScimTargetOperation Operation, JsonElement Values)> Delivered { get; } = [];

        /// <summary>Gets or sets the outcome reported instead of applying the next delivery.</summary>
        internal ScimTargetOutcome? NextOutcome { get; set; }

        public Task<long?> ObserveFenceAsync(
            string stream,
            ScimAccountIdentity identity,
            CancellationToken cancellationToken
        ) => _target.ObserveFenceAsync(stream, identity, cancellationToken);

        public Task<Guid?> ConfirmEffectAsync(
            ScimTargetOperation operation,
            string incarnation,
            CancellationToken cancellationToken
        ) => _target.ConfirmEffectAsync(operation, incarnation, cancellationToken);

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => _target.IsAuthorizedAsync(operation, fields, cancellationToken);

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            Delivered.Add((operation, values.Clone()));
            if (NextOutcome is { } outcome)
            {
                NextOutcome = null;

                return Task.FromResult(new ScimTargetResult(outcome));
            }

            return _target.DeliverAsync(operation, values, cancellationToken);
        }

        public Task<bool> IsAuthorizedAsync(
            ScimRepairRequest request,
            CancellationToken cancellationToken
        ) => _target.IsAuthorizedAsync(request, cancellationToken);

        public bool CanManage(
            ScimProvisioningScope administrator,
            ScimTargetOperation affected
        ) => _target.CanManage(administrator, affected);

        public Task<ScimRepairProof?> RepairAsync(
            ScimRepairRequest request,
            IReadOnlyList<ScimRepairItem> inputs,
            CancellationToken cancellationToken
        ) => _target.RepairAsync(request, inputs, cancellationToken);

        /// <summary>Delivers an earlier effect once more, as a late copy of it would arrive.</summary>
        internal async Task ReplayAsync(
            int index
        ) => await _target.DeliverAsync(Delivered[index].Operation, Delivered[index].Values, TestCancellationToken);
    }

    /// <summary>Records the notices about blocked effects.</summary>
    private sealed class IncidentLog : IScimIncidentSink
    {
        internal List<ScimIncidentStage> Stages { get; } = [];

        public Task<bool> NotifyAsync(
            ScimIncidentNotice notice,
            CancellationToken cancellationToken
        )
        {
            Stages.Add(notice.Stage);

            return Task.FromResult(true);
        }
    }
}
