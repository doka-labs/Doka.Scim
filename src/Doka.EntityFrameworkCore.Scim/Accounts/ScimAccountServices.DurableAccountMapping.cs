namespace Doka.EntityFrameworkCore.Scim;

public static partial class ScimAccountServices
{
    private sealed class AccountDispatcher<TStore, TReceiver> : IScimDeliveryRegistration
        where TStore : DbContext
        where TReceiver : class, IScimTargetReceiver
    {
        private readonly ScimDeliveryOptions _options;
        private readonly ScimDeliveryRoute _route;

        public AccountDispatcher(
            ScimDeliveryRoute route,
            ScimDeliveryOptions options
        )
        {
            _route = route;
            _options = options;
        }

        public IScimDeliveryDispatcher Resolve(
            IServiceProvider services
        )
        {
            var writer = services.GetRequiredService<EfScimStore<TStore>>();

            return new EfScimDeliveryDispatcher<TStore>(
                writer,
                _route,
                services.GetRequiredService<TReceiver>(),
                writer.Clock,
                _options,
                notices: services.GetService<IScimIncidentSink>());
        }
    }

    private sealed class DurableAccountHost<TStore> : IScimAccountHost<TStore>, IScimDeferredAccountEffects<TStore>
        where TStore : DbContext
    {
        private readonly IScimAccountBinding<TStore> _binding;
        private readonly TimeProvider _clock;
        private readonly ScimAccountPolicy _policy;
        private readonly IScimAccountDeliveryProof? _proof;
        private readonly bool _releaseOrigins;
        private readonly ScimDeliveryRoute _route;

        public DurableAccountHost(
            IScimAccountBinding<TStore> binding,
            ScimDeliveryRoute route,
            ScimAccountPolicy policy,
            bool releaseOrigins,
            IScimAccountDeliveryProof? proof,
            TimeProvider clock
        )
        {
            _binding = binding;
            _route = route;
            _policy = policy;
            _releaseOrigins = releaseOrigins;
            _proof = proof;
            _clock = clock;
        }

        public Task<ScimAccountIdentity?> ResolveAsync(
            TStore db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => _binding.ResolveAsync(db, scope, target, userId, cancellationToken);

        public Task<ScimLocalAccount> ReadAsync(
            TStore db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => _binding.ReadAsync(db, scope, target, account, cancellationToken);

        public Task AuthorizeAsync(
            TStore db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => _binding.AuthorizeAsync(
            db,
            scope,
            target,
            operation,
            userId,
            account,
            cancellationToken);

        public Task ApplyAsync(
            TStore db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => EnqueueAsync(db, projection, cancellationToken);

        public async Task<bool> IsFencedAsync(
            TStore db,
            ScimAccountIdentity identity,
            Guid? ownReceipt,
            CancellationToken cancellationToken
        )
        {
            var key = DeliveryKey(identity);
            var stream = ScimDeliveryProfile.StreamKey(_route.Destination, _route.Mapping, _route.Kind, key);
            var head = await db
                .Set<ScimDeliveryStreamRecord>()
                .AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == stream, cancellationToken)
                .ConfigureAwait(false);

            if (head is null
                || _proof is null)
            {
                return false;
            }

            var observed = await _proof
                .ObserveFenceAsync(stream, identity, cancellationToken)
                .ConfigureAwait(false);

            if (observed is null
                || observed < head.ConfirmedSequence
                || observed > head.LastSequence)
            {
                return false;
            }

            if (head.LastSequence == head.ConfirmedSequence)
            {
                return true;
            }

            if (!ownReceipt.HasValue
                || head.LastSequence != head.ConfirmedSequence + 1)
            {
                return false;
            }

            var id = ownReceipt.Value.ToString("N");

            return await db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .AnyAsync(
                    row => row.Stream == stream && row.Id == id && row.Sequence == head.LastSequence,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        public async Task<ScimResumeResult> ReceiptAsync(
            TStore db,
            ScimResumeResult pending,
            CancellationToken cancellationToken
        )
        {
            var id = pending.Evidence?.ToString("N");
            var row = await db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    message => message.Id == id && message.Destination == _route.Destination,
                    cancellationToken)
                .ConfigureAwait(false);

            var saved = await db
                .Set<ScimManagedProjectionReceipt>()
                .FindAsync([id], cancellationToken)
                .ConfigureAwait(false);

            if (saved is null)
            {
                return pending with
                {
                    State = ScimResumeState.Blocked,
                    Blocker = "target-evidence-unavailable",
                };
            }

            var expected = ScimJsonValues.Required<ScimTargetOperation>(saved.Operation);
            if (!expected.AccountProjection
                || expected.Tenant != _route.Tenant
                || expected.Target != _route.Target
                || expected.Source != _route.Source
                || expected.MessageId != id
                || expected.OperationId != pending.OperationId.ToString("D")
                || expected.ResourceRevision != pending.TargetRevision
                || (row is not null && row.Operation() != expected))
            {
                return pending with
                {
                    State = ScimResumeState.Blocked,
                    Blocker = "target-evidence-mismatch",
                };
            }

            if ((row is null || row.State == ScimDeliveryState.Confirmed)
                && _proof is not null)
            {
                var evidence = await _proof
                    .ConfirmEffectAsync(expected, pending.Incarnation, cancellationToken)
                    .ConfigureAwait(false);

                if (evidence is not { } verified
                    || verified == Guid.Empty)
                {
                    return pending with
                    {
                        State = ScimResumeState.Blocked,
                        Blocker = "target-proof-unavailable",
                    };
                }

                db
                    .GetService<ScimCreateSession>()
                    .Approve(db.Remove(saved));

                return pending with
                {
                    State = ScimResumeState.Confirmed,
                    Evidence = verified,
                };
            }

            return row?.State switch
            {
                ScimDeliveryState.Pending or ScimDeliveryState.Claimed => pending,
                _ => pending with
                {
                    State = ScimResumeState.Blocked,
                    Blocker = "target-effect-unconfirmed",
                },
            };
        }

        public Task EnqueueAsync(
            TStore db,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            var retire = projection is { Cause: "delete", RemainingLinks: 0 } && _policy.DeleteOwnedAccountOnLastSource;

            var transfer = projection is { Cause: "detach", RemoveProviderRights.Count: > 0 }
                && _policy.TransferWithdrawnRightsOnDetach;

            var impact = retire switch
            {
                true => ScimTargetImpact.Retire,
                false when projection.EffectiveActive == false => ScimTargetImpact.Deactivate,
                false when projection.RemoveProviderRights.Count > 0 => ScimTargetImpact.Revoke,
                false => ScimTargetImpact.Ordinary,
            };

            var payload = new JsonObject
            {
                ["cause"] = projection.Cause,
                ["changed"] = projection.Changed,
                ["linkVersions"] = JsonSerializer.SerializeToNode(projection.LinkVersions),
                ["account"] = projection.Account.Key,
                ["incarnation"] = projection.Account.Incarnation,
                ["desiredActive"] = projection.DesiredActive,
                ["localStatusOverride"] = projection.LocalStatusOverride,
                ["overrideExpires"] = projection.OverrideExpires,
                ["handoverStatus"] = projection.HandoverStatus,
                ["administrativeActive"] = projection.AdministrativeActive,
                ["effectiveActive"] = projection.EffectiveActive,
                ["addProviderRights"] = JsonSerializer.SerializeToNode(projection.AddProviderRights),
                ["removeProviderRights"] = JsonSerializer.SerializeToNode(projection.RemoveProviderRights),
                ["signalDeletionMarker"] = projection.SignalDeletionMarker,
                ["requestOwnedDeletion"] = retire,
                ["requestOwnershipTransfer"] = transfer,
            };

            if (projection.ProfileFields.Count > 0)
            {
                var fields = _releaseOrigins
                    ? projection.ProfileFields
                    : projection
                        .ProfileFields
                        .Select(change => change with
                        {
                            Origins = [],
                            MappingId = null,
                        })
                        .ToArray();

                payload["profileFields"] = JsonSerializer.SerializeToNode(fields);
            }

            if (_releaseOrigins)
            {
                payload["contributions"] = JsonSerializer.SerializeToNode(projection.Contributions);
            }

            if (_policy.ReleaseDeletionOriginToTarget
                && projection.DeletionOrigin is { } origin)
            {
                payload["deletionOrigin"] = JsonSerializer.SerializeToNode(origin);
            }

            var key = DeliveryKey(projection.Account);

            return _route.StageAsync(
                db,
                key,
                projection.TargetRevision,
                projection.OperationId,
                false,
                null,
                JsonSerializer.SerializeToElement(payload),
                _clock.GetUtcNow()
                    .UtcTicks,
                impact,
                [],
                null,
                null,
                cancellationToken);
        }

        private string DeliveryKey(
            ScimAccountIdentity identity
        ) => ScimIdentityReservation.KeyFor(_policy.Target, identity.Key, identity.Incarnation);
    }
}
