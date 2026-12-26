namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Registers a mapping that writes through another host context sharing the provider's actual
/// transaction.</summary>
[PublicAPI]
public static class ScimSharedTransactionMapping
{
    extension(
        IServiceCollection services
    )
    {
        /// <summary>Creates a fresh mapping context on the supplied open connection for each operation.</summary>
        /// <remarks>The context factory must leave ownership of the supplied connection with the SCIM context.
        /// The handler stages reversible work and leaves save, commit, rollback and disposal to the provider.</remarks>
        public IServiceCollection AddScimSharedTransactionMapping<TStore, TTarget, TMapping>(
            Action<IServiceProvider, DbConnection, DbContextOptionsBuilder<TTarget>> configureTarget
        )
            where TStore : DbContext
            where TTarget : DbContext
            where TMapping : class, IScimResourceMapping<TTarget>
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configureTarget);
            services.TryAddScoped<TMapping>();
            services.AddScoped<IScimResourceMapping<TStore>>(provider => Bind<TStore, TTarget>(
                provider,
                configureTarget,
                provider.GetRequiredService<TMapping>()));

            return services;
        }
    }

    internal static IScimResourceMapping<TStore> Bind<TStore, TTarget>(
        IServiceProvider provider,
        Action<IServiceProvider, DbConnection, DbContextOptionsBuilder<TTarget>> configureTarget,
        IScimResourceMapping<TTarget> mapping
    )
        where TStore : DbContext
        where TTarget : DbContext => new Participant<TStore, TTarget>(
        CreateContextFactory(provider, configureTarget),
        CreateContextFactory(provider, configureTarget, true),
        mapping);

    internal static Func<DbConnection, TTarget> CreateContextFactory<TTarget>(
        IServiceProvider provider,
        Action<IServiceProvider, DbConnection, DbContextOptionsBuilder<TTarget>> configureTarget,
        bool readOnly = false
    )
        where TTarget : DbContext => connection =>
    {
        var options = new DbContextOptionsBuilder<TTarget>();
        configureTarget(provider, connection, options);
        options.AddInterceptors(Boundary.Instance);
        if (readOnly)
        {
            options.AddInterceptors(NoSave.Instance);
        }

        return ActivatorUtilities.CreateInstance<TTarget>(provider, options.Options);
    };

    internal static Task<TResult> ExecuteAsync<TTarget, TResult>(
        DbContext context,
        Func<DbConnection, TTarget> create,
        Func<TTarget, CancellationToken, Task<TResult>> invoke,
        CancellationToken cancellationToken
    )
        where TTarget : DbContext => ExecuteAsync(context, create, invoke, false, cancellationToken);

    internal static async Task<TResult> ExecuteAsync<TTarget, TResult>(
        DbContext context,
        Func<DbConnection, TTarget> create,
        Func<TTarget, CancellationToken, Task<TResult>> invoke,
        bool readOnly,
        CancellationToken cancellationToken
    )
        where TTarget : DbContext
    {
        var owner = context.Database.CurrentTransaction
            ?? throw new InvalidOperationException("A SCIM write transaction is required.");

        var connection = context.Database.GetDbConnection();
        var target = create(connection);
        if (ReferenceEquals(target, context))
        {
            throw new InvalidOperationException("The secondary context factory returned the transaction owner.");
        }

        await using var releaseTarget = target.ConfigureAwait(false);
        if (!ReferenceEquals(connection, target.Database.GetDbConnection())
            || target.Database.CurrentTransaction is not null
            || target
                .ChangeTracker
                .Entries()
                .Any())
        {
            throw new InvalidOperationException("Expected a fresh target context on the SCIM connection.");
        }

        var transaction = owner.GetDbTransaction();
        var lease = await target
                .Database
                .UseTransactionAsync(transaction, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The target provider did not enlist in the SCIM transaction.");

        await using var releaseLease = lease.ConfigureAwait(false);
        if (!ReferenceEquals(lease.GetDbTransaction(), transaction))
        {
            throw new InvalidOperationException("The contexts must use the same physical transaction.");
        }

        var result = await invoke(target, cancellationToken)
            .ConfigureAwait(false);

        if (!ReferenceEquals(target.Database.CurrentTransaction, lease))
        {
            throw new InvalidOperationException("A mapping changed the transaction boundary.");
        }

        if (readOnly)
        {
            if (target.ChangeTracker.HasChanges())
            {
                throw new InvalidOperationException("A read-only account operation modified its target.");
            }
        }
        else
        {
            await target
                .SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken)
                .ConfigureAwait(false);
        }

        return result;
    }

    private sealed class NoSave : SaveChangesInterceptor
    {
        internal static NoSave Instance { get; } = new();

        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result
        ) => throw new InvalidOperationException("The selected shared account operation is read-only.");

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("The selected shared account operation is read-only.");
    }

    private sealed class Boundary : DbTransactionInterceptor
    {
        internal static Boundary Instance { get; } = new();

        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) => throw Violation();

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw Violation();

        public override InterceptionResult TransactionRollingBack(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) => throw Violation();

        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw Violation();

        private static InvalidOperationException Violation()
            => new("Only the SCIM transaction owner may end a shared write transaction.");
    }

    private sealed class Participant<TStore, TTarget> : IScimResourceMapping<TStore>
        where TStore : DbContext
        where TTarget : DbContext
    {
        private readonly Func<DbConnection, TTarget> _create;
        private readonly IScimResourceMapping<TTarget> _handler;
        private readonly Func<DbConnection, TTarget> _read;

        public Participant(
            Func<DbConnection, TTarget> create,
            Func<DbConnection, TTarget> read,
            IScimResourceMapping<TTarget> handler
        )
        {
            _create = create;
            _read = read;
            _handler = handler;
        }

        public Task StageAsync(
            TStore context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        ) => ExecuteAsync(
            context,
            _create,
            async (target, stageCancellationToken) =>
            {
                await _handler
                    .StageAsync(target, scope, change, stageCancellationToken)
                    .ConfigureAwait(false);

                if (change.After is null)
                {
                    // WHY: The target context saves right after this callback and is then disposed. A refusal by
                    // the database is proven afterwards through a fresh target context on the same connection.
                    context
                        .GetService<ScimCreateSession>()
                        .OwnedDeletionRestrictions
                        .AddRange(ScimOwnedDeletionRestriction.Capture(target, [], _read));
                }

                return true;
            },
            cancellationToken);
    }
}
