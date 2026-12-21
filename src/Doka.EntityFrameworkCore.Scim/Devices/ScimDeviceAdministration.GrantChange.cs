namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceAdministration<TContext>
{
    /// <summary>Holds one authorized grant change and applies it in its profile mutation.</summary>
    private sealed class GrantChange
    {
        private readonly string _actor;
        private readonly string? _administrativeBasis;
        private readonly IScimDeviceGrantAuthority _authority;
        private readonly string _basisKey;
        private readonly long _expectedGrantGeneration;
        private readonly string _key;
        private readonly bool _paused;
        private readonly string _policyGeneration;
        private readonly string _reason;
        private readonly string _requestingActor;
        private readonly string _resourceId;
        private readonly ScimDeviceDelegatedOperations _rights;
        private readonly ScimProvisioningScope _scope;
        private readonly EfScimStore<TContext> _store;
        private readonly string _target;
        private readonly ScimResourceTypeDefinition _type;
        private string? _owner;

        internal GrantChange(
            EfScimStore<TContext> store,
            IScimDeviceGrantAuthority authority,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            string actor,
            ScimDeviceDelegatedOperations rights,
            bool paused,
            long expectedGrantGeneration,
            string reason,
            string policyGeneration,
            string? administrativeBasis
        )
        {
            _store = store;
            _authority = authority;
            _scope = scope;
            _type = type;
            _resourceId = resourceId;
            _actor = actor;
            _rights = rights;
            _paused = paused;
            _expectedGrantGeneration = expectedGrantGeneration;
            _reason = reason;
            _policyGeneration = policyGeneration;
            _administrativeBasis = administrativeBasis;
            _key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, resourceId);
            _requestingActor = ScimDeviceGrants.ActorKey(scope, scope.ActorId);
            _target = ScimDeviceGrants.ActorKey(scope, actor);
            _basisKey = administrativeBasis is null
                ? _requestingActor
                : ScimIdentityReservation.KeyFor("device-exception", _requestingActor, administrativeBasis);
        }

        internal async Task<long> ApplyAsync(
            ScimCreateSession session,
            CancellationToken cancellationToken
        )
        {
            var db = _store.Context;
            _owner = await db
                .Set<ScimDeviceGrant>()
                .AsNoTracking()
                .Where(row => row.StorageKey == _key && row.Creator)
                .Select(row => row.ActorKey)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            Demand();
            session.BeforeCommit += Demand;
            if (!await db
                .Set<ScimResourceRecord>()
                .AnyAsync(row => row.StorageKey == _key && row.BaseSchemaId == _type.BaseSchema.Id, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Denied();
            }

            if (_owner == _target)
            {
                throw new InvalidOperationException("A grant operation cannot change the creator binding.");
            }

            var generation = await ExpectedGenerationAsync(db, cancellationToken)
                .ConfigureAwait(false);

            var grant = await db
                .Set<ScimDeviceGrantBasis>()
                .AsTracking()
                .Where(row => row.StorageKey == _key && row.ActorKey == _target)
                .SingleOrDefaultAsync(row => row.BasisKey == _basisKey, cancellationToken)
                .ConfigureAwait(false);

            if (_rights == ScimDeviceDelegatedOperations.None
                && grant is null)
            {
                return _expectedGrantGeneration;
            }

            ApplyRights(session, grant);

            return Record(session, generation);
        }

        /// <summary>Reads the target actor's grant generation and requires the expected revision.</summary>
        private async Task<ScimDeviceGrantGeneration?> ExpectedGenerationAsync(
            TContext db,
            CancellationToken cancellationToken
        )
        {
            var generation = await db
                .Set<ScimDeviceGrantGeneration>()
                .AsTracking()
                .SingleOrDefaultAsync(row => row.ActorKey == _target, cancellationToken)
                .ConfigureAwait(false);

            if ((generation?.Revision ?? 0L) != _expectedGrantGeneration)
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.Conflict, null, "The grant generation changed.");
            }

            return generation;
        }

        private void Demand()
        {
            if (_owner is null
                || !(_administrativeBasis is null
                    ? _authority.CanChangeGrant(
                        _scope,
                        _type,
                        _resourceId,
                        _actor,
                        _owner == _requestingActor,
                        _rights,
                        _paused,
                        _reason,
                        _policyGeneration)
                    : _authority.CanManageAdministrativeBasis(
                        _scope,
                        _type,
                        _resourceId,
                        _actor,
                        _administrativeBasis,
                        _rights,
                        _paused,
                        _reason,
                        _policyGeneration)))
            {
                throw Denied();
            }
        }

        private void ApplyRights(
            ScimCreateSession session,
            ScimDeviceGrantBasis? grant
        )
        {
            var db = _store.Context;
            if (_rights == ScimDeviceDelegatedOperations.None)
            {
                // WHY: The caller returns before this point when no rights remain and no grant exists.
                session.Approve(
                    db.Remove(grant ?? throw new InvalidOperationException("A revoked device grant exists.")));

                return;
            }

            var creatorDerived = _administrativeBasis is null && _owner == _requestingActor;
            grant ??= db.Add(new ScimDeviceGrantBasis(_key, _target, _basisKey) { CreatorDerived = creatorDerived })
                .Entity;

            grant.Read = _rights.HasFlag(ScimDeviceDelegatedOperations.Read);
            grant.Replace = _rights.HasFlag(ScimDeviceDelegatedOperations.Replace);
            grant.Patch = _rights.HasFlag(ScimDeviceDelegatedOperations.Patch);
            grant.Delete = _rights.HasFlag(ScimDeviceDelegatedOperations.Delete);
            grant.Paused = _paused;

            db.ChangeTracker.DetectChanges();
            session.Approve(db.Entry(grant));
        }

        private long Record(
            ScimCreateSession session,
            ScimDeviceGrantGeneration? generation
        )
        {
            var db = _store.Context;
            generation ??= db.Add(new ScimDeviceGrantGeneration(actorKey: _target))
                .Entity;

            generation.Revision = checked(_expectedGrantGeneration + 1);
            db.ChangeTracker.DetectChanges();
            session.Approve(db.Entry(generation));
            session.Approve(
                db.Add(
                    new ScimDeviceGrantChange(
                        actorKey: _target,
                        resourceKey: _key,
                        administratorKey: _requestingActor,
                        reason: _administrativeBasis is null
                            ? _reason
                            : JsonSerializer.Serialize(
                                new
                                {
                                    basisKey = _basisKey,
                                    reason = _reason,
                                }),
                        generation: _policyGeneration)
                    {
                        Revision = generation.Revision,
                        Operations = _rights,
                        Paused = _paused,
                        UtcTicks = _store.Clock.GetUtcNow()
                            .UtcTicks,
                    }));

            return generation.Revision;
        }
    }
}
