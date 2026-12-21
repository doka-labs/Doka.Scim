namespace Doka.EntityFrameworkCore.Scim;

public static partial class ScimAccountServices
{
    private sealed class SharedAccountHost<TStore, TTarget> : IScimAccountHost<TStore>,
        IScimAccountOwnershipHost<TStore>
        where TStore : DbContext
        where TTarget : DbContext
    {
        private readonly Func<DbConnection, TTarget> _create;
        private readonly IScimAccountHost<TTarget> _host;
        private readonly Func<DbConnection, TTarget> _read;

        public SharedAccountHost(
            Func<DbConnection, TTarget> create,
            Func<DbConnection, TTarget> read,
            IScimAccountHost<TTarget> host
        )
        {
            _create = create;
            _read = read;
            _host = host;
        }

        private IScimAccountOwnershipHost<TTarget> Ownership => _host as IScimAccountOwnershipHost<TTarget>
            ?? throw new InvalidOperationException("The selected target operation requires an ownership adapter.");

        public Task<ScimAccountIdentity?> ResolveAsync(
            TStore db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => ScimSharedTransactionMapping.ExecuteAsync(
            db,
            _create,
            context => _host.ResolveAsync(context, scope, target, userId, cancellationToken),
            cancellationToken);

        public Task<ScimLocalAccount> ReadAsync(
            TStore db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => ScimSharedTransactionMapping.ExecuteAsync(
            db,
            _read,
            context => _host.ReadAsync(context, scope, target, account, cancellationToken),
            true,
            cancellationToken);

        public Task AuthorizeAsync(
            TStore db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => StageAsync(
            db,
            context => _host.AuthorizeAsync(
                context,
                scope,
                target,
                operation,
                userId,
                account,
                cancellationToken),
            true,
            cancellationToken);

        public Task ApplyAsync(
            TStore db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => StageAsync(
            db,
            context => _host.ApplyAsync(context, scope, projection, cancellationToken),
            cancellationToken);

        public Task<bool> TryStageOwnedDeletionAsync(
            TStore db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => ScimSharedTransactionMapping.ExecuteAsync(
            db,
            _create,
            async context =>
            {
                var staged = await Ownership
                    .TryStageOwnedDeletionAsync(context, scope, projection, cancellationToken)
                    .ConfigureAwait(false);

                if (staged)
                {
                    // WHY: The target context saves right after this callback and is then disposed. A refusal by
                    // the database is proven afterwards through a fresh target context on the same connection.
                    db
                        .GetService<ScimCreateSession>()
                        .OwnedDeletionRestrictions
                        .AddRange(ScimOwnedDeletionRestriction.Capture(context, [], _read));
                }

                return staged;
            },
            cancellationToken);

        public Task TransferRightsOnDetachAsync(
            TStore db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => StageAsync(
            db,
            context => Ownership.TransferRightsOnDetachAsync(context, scope, projection, cancellationToken),
            cancellationToken);

        private Task<bool> StageAsync(
            TStore db,
            Func<TTarget, Task> stage,
            CancellationToken cancellationToken
        ) => StageAsync(db, stage, false, cancellationToken);

        private Task<bool> StageAsync(
            TStore db,
            Func<TTarget, Task> stage,
            bool readOnly,
            CancellationToken cancellationToken
        ) => ScimSharedTransactionMapping.ExecuteAsync(
            db,
            readOnly
                ? _read
                : _create,
            async context =>
            {
                await stage(context)
                    .ConfigureAwait(false);

                return true;
            },
            readOnly,
            cancellationToken);
    }
}
