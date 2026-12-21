namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManagementRecoverySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimManagementRecoverySpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;
    private static ScimProvisioningScope Scope => new("company", "hr", "delegated-admin");

    private static DbContextOptionsBuilder<TContext> HostBuilder<TContext>(
        ScimTestDatabase database
    )
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.UseHost(builder);

        return builder;
    }

    private static DbContextOptionsBuilder<TContext> HostBuilder<TContext>(
        ScimTestDatabase database,
        DbConnection connection
    )
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.UseHost(builder, connection);

        return builder;
    }

    private static EfScimManagementRecovery<Db> CreateService(
        Db db,
        IScimRecoveryArea<Db> area
    ) => new(new EfScimStore<Db>(db, new ScimUserNamePreparation(), TimeProvider.System, []), [area]);

    private sealed class TargetLockCollision : DbCommandInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal))
            {
                Armed = false;
                throw new SerializationFailure();
            }

            return new ValueTask<InterceptionResult<int>>(result);
        }
    }

    private sealed class SerializationFailure : DbException
    {
        public override string SqlState => "40001";
    }

    private sealed class Compensation : IScimRecoveryArea<Db>, IScimRecoveryCompensation<Db>
    {
        public bool Available { get; set; }
        public bool Occupied { get; set; }
        public string Area => "account";

        public Task<bool> CanManageAsync(
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        ) => Task.FromResult(scope.ActorId == "delegated-admin");

        public Task<ScimResumeAnalysis> InspectAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            new ScimResumeAnalysis(
                3,
                5,
                Occupied
                    ? "unrelated"
                    : null,
                target.Configuration,
                [],
                [],
                ["replacement"],
                [],
                true));

        public Task<ScimResumeResult> ApplyAsync(
            Db db,
            ScimProvisioningScope scope,
            Guid operationId,
            ScimResumeTarget target,
            ScimResumeAnalysis current,
            ScimResumeResult? pending,
            CancellationToken cancellationToken
        )
        {
            db.Targets.Add(new Local { Id = target.ObjectKey });

            return Task.FromResult(
                new ScimResumeResult(ScimResumeState.Confirmed, operationId, target.Incarnation, 4, 6, Guid.NewGuid()));
        }

        public Task<IReadOnlyList<string>> CheckCompensationAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<string>>(
            Available
                ? []
                : ["missing-compensation-grant"]);
    }

    private sealed class AccountArea : IScimRecoveryArea<Db>
    {
        public bool MutatePreview { get; set; }
        public bool Allowed { get; set; } = true;
        public bool Fenced { get; set; } = true;
        public bool ForeignProof { get; set; }
        public ScimResumeResult? SubstituteProof { get; set; }
        public string Incarnation { get; set; } = "incarnation-A";
        string IScimRecoveryArea<Db>.Area => "account";

        public Task<bool> CanManageAsync(
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        ) => Task.FromResult(Allowed && scope.ActorId == "delegated-admin");

        public async Task<ScimResumeAnalysis> InspectAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimResumeTarget target,
            CancellationToken cancellationToken
        )
        {
            if (MutatePreview)
            {
                await db.Targets.ExecuteUpdateAsync(
                    updates => updates.SetProperty(x => x.Applied, 99),
                    cancellationToken);
            }

            var value = await db
                .Targets
                .AsNoTracking()
                .SingleAsync(x => x.Id == target.ObjectKey, cancellationToken);

            return new ScimResumeAnalysis(
                3 + value.Applied,
                5 + value.Applied,
                Incarnation,
                target.Configuration,
                ["reconcile"],
                [],
                ["account"],
                ["profile.department"],
                Fenced);
        }

        public async Task<ScimResumeResult> ApplyAsync(
            Db db,
            ScimProvisioningScope scope,
            Guid operationId,
            ScimResumeTarget target,
            ScimResumeAnalysis current,
            ScimResumeResult? pending,
            CancellationToken cancellationToken
        )
        {
            if (pending is null)
            {
                var value = await db.Targets.SingleAsync(x => x.Id == target.ObjectKey, cancellationToken);
                value.Applied++;

                return new ScimResumeResult(ScimResumeState.AwaitingProjection, operationId, Incarnation, 4, 6, null);
            }

            return SubstituteProof
                ?? new ScimResumeResult(
                    ScimResumeState.Confirmed,
                    ForeignProof
                        ? Guid.NewGuid()
                        : operationId,
                    Incarnation,
                    4,
                    6,
                    Guid.NewGuid());
        }
    }

    private sealed class Db : DbContext
    {
        public Db(
            DbContextOptions<Db> options
        ) : base(options) { }

        public DbSet<Local> Targets => Set<Local>();
    }

    private sealed class Local
    {
        public required string Id { get; init; }
        public int Applied { get; set; }
    }
}
