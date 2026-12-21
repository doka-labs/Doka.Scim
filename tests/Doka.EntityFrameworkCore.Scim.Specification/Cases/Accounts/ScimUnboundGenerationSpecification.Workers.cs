using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUnboundGenerationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PendingUnboundGenerationAsync_FirstGeneration_ListsOnlyTheUserOfTheExactTarget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var pending = await run.Admin.PendingUnboundGenerationAsync(
            ScimUnboundGenerationValues.IdpScope,
            "app",
            1,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            run.Matched,
            Assert.Single(pending)
                .UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileUnboundAsync_SixConcurrentWorkers_AdvanceTheSubjectExactlyOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        var before = run.Host.Resolutions;

        // Act
        var results = await run.ReconcileTogetherAsync();

        // Assert
        Assert.Equal([200, 412, 412, 412, 412, 412], results.Order());
        Assert.Equal(before + 1, run.Host.Resolutions);
        Assert.Empty(
            await run.Admin.PendingUnboundGenerationAsync(
                ScimUnboundGenerationValues.IdpScope,
                "app",
                1,
                TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingActivationAsync_AfterTheReconciliation_ListsOnlyTheUserOfAnotherTarget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(UnboundStage.Reconciled);

        // Act
        var pending = await run.Admin.PendingActivationAsync(
            ScimUnboundGenerationValues.IdpScope,
            "app",
            10,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            run.OnlyUpper,
            Assert.Single(pending)
                .UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingUnboundGenerationAsync_PaddedTarget_ListsTheUserItNeverSaw(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(UnboundStage.Reconciled);
        var paddedAdmin = run.PaddedAdmin();

        // Act
        var pending = await paddedAdmin.PendingUnboundGenerationAsync(
            ScimUnboundGenerationValues.IdpScope,
            "app ",
            10,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            run.OnlyUpper,
            Assert.Single(pending)
                .UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingActivationAsync_PaddedTarget_ListsTheUserItSawUnbound(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(UnboundStage.Reconciled);
        var paddedAdmin = run.PaddedAdmin();

        // Act
        var pending = await paddedAdmin.PendingActivationAsync(
            ScimUnboundGenerationValues.IdpScope,
            "app ",
            10,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            run.Matched,
            Assert.Single(pending)
                .UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAsync_SixConcurrentWorkers_ActivateExactlyOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(UnboundStage.Reconciled);
        var before = run.Host.Resolutions;

        // Act
        var results = await run.ActivateTogetherAsync();

        // Assert
        Assert.Equal([200, 412, 412, 412, 412, 412], results.Order());
        Assert.Equal(before + 1, run.Host.Resolutions);
        Assert.Empty(
            await run.Admin.PendingActivationAsync(
                ScimUnboundGenerationValues.IdpScope,
                "app",
                2,
                TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_ExplicitLinkRacingAnActivation_BindsTheExplicitIdentity(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(UnboundStage.Activated);
        var competing = await run.CreatePlainUserAsync("explicit-binding");
        var candidate = (await run.Admin.PendingActivationAsync(
            ScimUnboundGenerationValues.IdpScope,
            "app",
            10,
            TestCancellationToken)).Single();

        // Act
        var activation = await run.LinkRacingActivationAsync(competing, candidate);

        // Assert
        Assert.Equal(competing, candidate.UserId);
        Assert.True(activation is null or ScimProtocolException { Status: 412 });
        var inspected = await run.Admin.InspectAsync(
            ScimUnboundGenerationValues.IdpScope,
            "app",
            competing,
            TestCancellationToken);

        Assert.Equal(ScimUnboundGenerationValues.UnboundRun.Identity, inspected?.Account);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_OrdinaryWriteRacingAnApprovedActivation_KeepsTheSourceActiveWithoutPending(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(UnboundStage.ExplicitlyLinked);
        var updated = await run.CreatePlainUserAsync("normal-write");
        var observed = (await run.Admin.PendingActivationAsync(
            ScimUnboundGenerationValues.IdpScope,
            "app",
            10,
            TestCancellationToken)).Single();

        // Act
        var activation = await run.WriteRacingActivationAsync(updated, observed);

        // Assert
        Assert.Equal(updated, observed.UserId);
        Assert.True(activation is null or ScimProtocolException { Status: 412 });
        Assert.Empty(
            await run.Admin.PendingActivationAsync(
                ScimUnboundGenerationValues.IdpScope,
                "app",
                2,
                TestCancellationToken));

        Assert.True(
            (await run.Admin.InspectAsync(ScimUnboundGenerationValues.IdpScope, "app", updated, TestCancellationToken))
            ?.SourceActive);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingUnboundGenerationAsync_UpperCaseTarget_ListsBothUsersAndKeepsTheFirstGeneration(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await UnboundRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(UnboundStage.OrdinarilyWritten);
        var upper = UnboundRun.Mapping(run.Host, "APP", 2);
        var separate = new ScimAccountAdministration<Db>(MappedStore(run.Seed, upper), [upper]);

        // Act
        var pending = await separate.PendingUnboundGenerationAsync(
            ScimUnboundGenerationValues.IdpScope,
            "APP",
            3,
            TestCancellationToken);

        // Assert
        Assert.Equal(2, pending.Count);
        Assert.Equal(
            1,
            (await separate.InspectAsync(
                ScimUnboundGenerationValues.IdpScope,
                "APP",
                run.OnlyUpper,
                TestCancellationToken))?.Generation);
    }

    private enum UnboundStage
    {
        Seeded,
        Reconciled,
        Activated,
        ExplicitlyLinked,
        OrdinarilyWritten,
    }

    /// <summary>
    /// Two users of the IdP: one created while only the APP and padded app targets were mapped, and one while the
    /// exact app target was mapped too; generation 2 of app is the next policy, whose host never matches an account.
    /// </summary>
    private sealed class UnboundRun : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ScimAccountMapping<Db> _next;
        private readonly DbContextOptions<Db> _options;
        private UnboundStage _stage = UnboundStage.Seeded;

        private UnboundRun(
            ScimTestDatabase database,
            DbContextOptions<Db> options
        )
        {
            _database = database;
            _options = options;
            Seed = new Db(options);
            _next = Mapping(Host, "app", 2);
            Admin = new ScimAccountAdministration<Db>(MappedStore(Seed, _next), [_next]);
        }

        internal Unmatched Host { get; } = new();

        internal Db Seed { get; }

        internal ScimAccountAdministration<Db> Admin { get; }

        internal string OnlyUpper { get; private set; } = string.Empty;

        internal string Matched { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await Seed.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static ScimAccountMapping<Db> Mapping(
            Unmatched host,
            string target,
            int generation
        ) => new(
            new ScimAccountPolicy("tenant", target, generation, null, []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        internal static async Task<UnboundRun> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var run = new UnboundRun(database, LinkOptions(database));
            await run
                .Seed
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(TestCancellationToken);

            var first = Mapping(run.Host, "APP", 1);
            run.OnlyUpper = (await MappedStore(run.Seed, first, Mapping(run.Host, "app ", 1))
                .CreateUserAsync(
                    ScimUnboundGenerationValues.IdpScope,
                    new ScimUserCreate("upper"),
                    TestCancellationToken)).Id;

            run.Matched = (await MappedStore(run.Seed, first, Mapping(run.Host, "app", 1))
                .CreateUserAsync(
                    ScimUnboundGenerationValues.IdpScope,
                    new ScimUserCreate("matched"),
                    TestCancellationToken)).Id;

            return run;
        }

        /// <summary>Moves the users through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            UnboundStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        /// <summary>
        /// Lets six workers on contexts of their own reconcile the unbound subject at the same moment.
        /// </summary>
        internal async Task<int[]> ReconcileTogetherAsync()
        {
            var candidate = (await Admin.PendingUnboundGenerationAsync(
                ScimUnboundGenerationValues.IdpScope,
                "app",
                1,
                TestCancellationToken)).Single();

            return await TogetherAsync(worker => worker.ReconcileUnboundAsync(
                ScimUnboundGenerationValues.IdpScope,
                candidate,
                TestCancellationToken));
        }

        /// <summary>
        /// Lets six workers on contexts of their own activate the pending subject at the same moment.
        /// </summary>
        internal async Task<int[]> ActivateTogetherAsync()
        {
            var activation = (await Admin.PendingActivationAsync(
                ScimUnboundGenerationValues.IdpScope,
                "app",
                10,
                TestCancellationToken)).Single();

            return await TogetherAsync(worker => worker.ActivateAsync(
                ScimUnboundGenerationValues.IdpScope,
                activation,
                TestCancellationToken));
        }

        /// <summary>Gets an administration of generation 2 for the target app with a trailing space.</summary>
        internal ScimAccountAdministration<Db> PaddedAdmin()
        {
            var padded = Mapping(Host, "app ", 2);
            return new ScimAccountAdministration<Db>(MappedStore(Seed, padded), [padded]);
        }

        internal async Task<string> CreatePlainUserAsync(
            string userName
        )
        {
            var plain = new EfScimStore<Db>(Seed, new ScimUserNamePreparation(), TimeProvider.System, []);

            return (await plain.CreateUserAsync(
                ScimUnboundGenerationValues.IdpScope,
                new ScimUserCreate(userName),
                TestCancellationToken)).Id;
        }

        /// <summary>
        /// Links the user explicitly while another worker activates it; returns what the activation threw.
        /// </summary>
        internal async Task<Exception?> LinkRacingActivationAsync(
            string userId,
            ScimAccountActivation candidate
        )
        {
            await using var explicitDb = new Db(_options);
            await using var activationDb = new Db(_options);
            var explicitWorker = new ScimAccountAdministration<Db>(MappedStore(explicitDb, _next), [_next]);
            var activationWorker = new ScimAccountAdministration<Db>(MappedStore(activationDb, _next), [_next]);
            var link = explicitWorker.LinkAsync(
                ScimUnboundGenerationValues.IdpScope,
                "app",
                userId,
                ScimUnboundGenerationValues.UnboundRun.Identity,
                0,
                TestCancellationToken);

            var activation = await Record.ExceptionAsync(() => activationWorker.ActivateAsync(
                ScimUnboundGenerationValues.IdpScope,
                candidate,
                TestCancellationToken));

            await link;

            return activation;
        }

        /// <summary>
        /// Writes the user through the store while another worker activates it; returns what it threw.
        /// </summary>
        internal async Task<Exception?> WriteRacingActivationAsync(
            string userId,
            ScimAccountActivation candidate
        )
        {
            await using var ordinaryDb = new Db(_options);
            await using var approvedDb = new Db(_options);
            var approved = new ScimAccountAdministration<Db>(MappedStore(approvedDb, _next), [_next]);
            var type = ScimIdentityResourceTypes.User;
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        userName = "normal-write",
                        active = true,
                    }),
                type);

            var write = MappedStore(ordinaryDb, _next)
                .ReplaceAsync(ScimUnboundGenerationValues.IdpScope, type, userId, input, null, TestCancellationToken);

            var activation = await Record.ExceptionAsync(() => approved.ActivateAsync(
                ScimUnboundGenerationValues.IdpScope,
                candidate,
                TestCancellationToken));

            await write;

            return activation;
        }

        private async Task<int[]> TogetherAsync(
            Func<ScimAccountAdministration<Db>, Task> act
        )
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var attempts = Enumerable
                .Range(0, 6)
                .Select(async _ =>
                {
                    await start.Task.WaitAsync(TestCancellationToken);

                    return await ScimBusyRepetition.RunAsync(
                        async () =>
                        {
                            await using var db = new Db(_options);
                            try
                            {
                                await act(new ScimAccountAdministration<Db>(MappedStore(db, _next), [_next]));
                                return 200;
                            }
                            catch (ScimProtocolException error) when (!ScimBusyRepetition.IsBusy(error))
                            {
                                return error.Status;
                            }
                        },
                        TestCancellationToken);
                })
                .ToArray();

            start.SetResult();

            return await Task.WhenAll(attempts);
        }

        // WHY: Every stage races on the state the stage before it committed: the activation needs the reconciled
        // generation, and the explicit link and the ordinary write each need the activation of the users before.
        private async Task EnterAsync(
            UnboundStage stage
        )
        {
            switch (stage)
            {
                case UnboundStage.Reconciled:
                    await ReconcileTogetherAsync();
                    break;
                case UnboundStage.Activated:
                    await ActivateTogetherAsync();
                    break;
                case UnboundStage.ExplicitlyLinked:
                    var competing = await CreatePlainUserAsync("explicit-binding");
                    var candidate = (await Admin.PendingActivationAsync(
                        ScimUnboundGenerationValues.IdpScope,
                        "app",
                        10,
                        TestCancellationToken)).Single();

                    await LinkRacingActivationAsync(competing, candidate);
                    break;
                case UnboundStage.OrdinarilyWritten:
                    var updated = await CreatePlainUserAsync("normal-write");
                    var observed = (await Admin.PendingActivationAsync(
                        ScimUnboundGenerationValues.IdpScope,
                        "app",
                        10,
                        TestCancellationToken)).Single();

                    await WriteRacingActivationAsync(updated, observed);
                    break;
                case UnboundStage.Seeded:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }
}
