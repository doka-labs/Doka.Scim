namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Connects a compiled profile map to the application's authorized link and field-ownership policy.</summary>
[PublicAPI]
public static class ScimProfileMappingExtensions
{
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Registers an owned account profile for the matching account projection in direct, shared-transaction, or
        ///     durable mode.
        /// </summary>
        public IServiceCollection AddScimManagedProfile<TContext, TTarget>(
            ScimManagedProfile<TTarget> profile
        )
            where TContext : DbContext
            where TTarget : class
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(profile);
            var mapping = new ScimManagedProfileMapping<TContext, TTarget>(profile);
            ScimAccountRegistrations<TContext>
                .Register(services)
                .Configure(registrations => registrations.Profiles.Add(mapping));

            return services;
        }

        /// <summary>Registers a scoped application projection in the central resource-write transaction.</summary>
        public IServiceCollection AddScimProfileMapping<TContext, TTarget>(
            ScimProfileProjection<TTarget> projection,
            Func<TContext, ScimProvisioningScope, string, CancellationToken, Task<ScimProfileTarget<TTarget>?>> resolve
        )
            where TContext : DbContext
            where TTarget : class
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(projection);
            ArgumentNullException.ThrowIfNull(resolve);
            services.AddScoped<IScimResourceMapping<TContext>>(provider => new Participant<TContext, TContext, TTarget>(
                projection,
                resolve,
                provider.GetService<IScimProfileManagerAccess>(),
                static (db, stage, cancellationToken) => stage(db, cancellationToken)));

            return services;
        }

        /// <summary>Applies the same compiled field map in a fresh application context enlisted in the SCIM
        /// transaction.</summary>
        public IServiceCollection AddScimSharedProfileMapping<TStore, TApplication, TTarget>(
            ScimProfileProjection<TTarget> projection,
            Action<IServiceProvider, DbConnection, DbContextOptionsBuilder<TApplication>> configureTarget,
            Func<TApplication, ScimProvisioningScope, string, CancellationToken, Task<ScimProfileTarget<TTarget>?>>
                resolve
        )
            where TStore : DbContext
            where TApplication : DbContext
            where TTarget : class
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(projection);
            ArgumentNullException.ThrowIfNull(configureTarget);
            ArgumentNullException.ThrowIfNull(resolve);
            services.AddScoped<IScimResourceMapping<TStore>>(provider =>
            {
                var create = ScimSharedTransactionMapping.CreateContextFactory(provider, configureTarget);

                return new Participant<TStore, TApplication, TTarget>(
                    projection,
                    resolve,
                    provider.GetService<IScimProfileManagerAccess>(),
                    (db, stage, cancellationToken) => ScimSharedTransactionMapping.ExecuteAsync(
                        db,
                        create,
                        stage,
                        cancellationToken));
            });

            return services;
        }
    }

    private sealed class Participant<TStore, TApplication, TTarget> : IScimResourceMapping<TStore>
        where TStore : DbContext
        where TApplication : DbContext
        where TTarget : class
    {
        private readonly Func<TStore, Func<TApplication, CancellationToken, Task<bool>>, CancellationToken, Task<bool>>
            _execute;

        private readonly IScimProfileManagerAccess? _managerAccess;
        private readonly HashSet<string> _managerFields;
        private readonly ScimProfileProjection<TTarget> _projection;

        private readonly ScimProfileManagerRecipient _recipient;

        private readonly Func<TApplication, ScimProvisioningScope, string, CancellationToken,
            Task<ScimProfileTarget<TTarget>?>> _resolve;

        public Participant(
            ScimProfileProjection<TTarget> projection,
            Func<TApplication, ScimProvisioningScope, string, CancellationToken, Task<ScimProfileTarget<TTarget>?>>
                resolve,
            IScimProfileManagerAccess? managerAccess,
            Func<TStore, Func<TApplication, CancellationToken, Task<bool>>, CancellationToken, Task<bool>> execute
        )
        {
            _projection = projection;
            _resolve = resolve;
            _managerAccess = managerAccess;
            _execute = execute;
            _managerFields = projection
                .Destinations
                .Where(name => ScimProfileManagerDisplay.Selects(projection, name))
                .ToHashSet(StringComparer.Ordinal);

            _recipient = new ScimProfileManagerRecipient(projection.MappingId, projection.Generation);
        }

        public async Task StageAsync(
            TStore db,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            if (change.After is null
                || !_projection.ResourceType.MatchesCollection(
                    change.Type.Name,
                    change.Type.Endpoint,
                    change.Type.BaseSchema.Id))
            {
                return;
            }

            await _execute(
                    db,
                    async (application, stageCancellationToken) =>
                    {
                        var target = await _resolve(
                                application,
                                scope,
                                change
                                    .After
                                    .Resource
                                    .GetProperty(ScimAttributeNames.Id)
                                    .GetRequiredString(),
                                stageCancellationToken)
                            .ConfigureAwait(false);

                        if (target is null)
                        {
                            return false;
                        }

                        var prior = change.Before?.Resource ?? default;
                        if (_managerFields.Count == 0)
                        {
                            _projection.Apply(target.Account, prior, change.After.Resource, target.CanApply);
                            return true;
                        }

                        var authorized = _managerFields.Any(target.CanApply)
                            ? _managerAccess
                            : null;

                        var previous = await ScimProfileManagerDisplay
                            .ReadAsync(
                                db,
                                scope,
                                _recipient,
                                scope.SourceId,
                                change.Type,
                                prior,
                                authorized,
                                stageCancellationToken)
                            .ConfigureAwait(false);

                        var next = await ScimProfileManagerDisplay
                            .ReadAsync(
                                db,
                                scope,
                                _recipient,
                                scope.SourceId,
                                change.Type,
                                change.After.Resource,
                                authorized,
                                stageCancellationToken)
                            .ConfigureAwait(false);

                        _projection.Apply(
                            target.Account,
                            prior,
                            change.After.Resource,
                            target.CanApply,
                            _managerFields,
                            previous,
                            next);

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
