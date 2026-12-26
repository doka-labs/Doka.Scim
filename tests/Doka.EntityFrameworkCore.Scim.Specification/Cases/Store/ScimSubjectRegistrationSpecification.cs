namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSubjectRegistrationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimSubjectRegistrationSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    [DatabaseLines(3)]
    [DatabaseLines(4)]
    public async Task CreateForSubjectAsync_CompetingRegistrationsOfOneSubject_OneCommitsAndTheOtherGets404(
        int databaseLevel,
        int efLevel,
        int wave
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(wave, TestCancellationToken);

        // Act
        var results = await registrations.RaceAsync(wave, TestCancellationToken);

        // Assert
        Assert.Equal([201, 404], results.Order());
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    [DatabaseLines(3)]
    [DatabaseLines(4)]
    public async Task CreateForSubjectAsync_CompetingRegistrationsOfOneSubject_KeepOneUserBindingAndJournalEntryEach(
        int databaseLevel,
        int efLevel,
        int wave
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(wave, TestCancellationToken);

        // Act
        await registrations.RaceAsync(wave, TestCancellationToken);

        // Assert
        var db = registrations.Db;
        Assert.Equal(
            wave + 1,
            await db
                .Set<ScimUser>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            wave + 1,
            await db
                .Set<ScimSubjectBindingRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            wave + 1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>
    /// A SCIM store whose subject registrations race in waves: each wave registers one subject from two independent
    /// connections, with the same account on even waves and with two accounts on odd waves.
    /// </summary>
    private sealed class SubjectRegistrations : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _view;

        private SubjectRegistrations(
            ScimTestDatabase database
        )
        {
            _database = database;
            var services = new ServiceCollection();
            services.AddDbContext<Host>(options => database.UseHost(options));
            services.AddScimResourceStore<Host>("Me_");
            _provider = services.BuildServiceProvider();
            _view = _provider.CreateAsyncScope();
            Db = _view.ServiceProvider.GetRequiredService<Host>();
            Lookup = _view.ServiceProvider.GetRequiredService<IScimSubjectCreationStore>();
        }

        internal Host Db { get; }

        internal IScimSubjectCreationStore Lookup { get; }

        internal IServiceProvider Services => _view.ServiceProvider;

        public async ValueTask DisposeAsync()
        {
            await _view.DisposeAsync();
            await _provider.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<SubjectRegistrations> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var registrations = new SubjectRegistrations(
                await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));

            await registrations
                .Db
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(TestCancellationToken);

            return registrations;
        }

        /// <summary>Runs the given number of waves before the one a case observes.</summary>
        internal async Task ArrangeWavesAsync(
            int count,
            CancellationToken cancellationToken
        )
        {
            for (var wave = 0; wave < count; wave++)
            {
                await RaceAsync(wave, cancellationToken);
            }
        }

        /// <summary>Lets both registrations of the wave start together and returns their status codes.</summary>
        internal async Task<int[]> RaceAsync(
            int wave,
            CancellationToken cancellationToken
        )
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var subject = "subject-" + wave.ToString(CultureInfo.InvariantCulture);
            var first = RegisterAsync(subject, subject + "-first", gate.Task, cancellationToken);
            var second = RegisterAsync(
                subject,
                wave % 2 == 0
                    ? subject + "-first"
                    : subject + "-second",
                gate.Task,
                cancellationToken);

            gate.SetResult();

            return await Task.WhenAll(first, second);
        }

        /// <summary>Registers the first subject in another inventory and returns the new resource id.</summary>
        internal async Task<string> RegisterElsewhereAsync(
            ScimProvisioningScope owner,
            CancellationToken cancellationToken
        )
        {
            var input = ScimResourceInputValidator.Parse(
                """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"another-registration"}"""u8
                    .ToArray(),
                ScimIdentityResourceTypes.User);

            var registered = await Lookup.CreateForSubjectAsync(
                owner,
                "subject-0",
                ScimIdentityResourceTypes.User,
                input,
                cancellationToken);

            return registered
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The registration has no id.");
        }

        internal Task<string?> FindAsync(
            ScimProvisioningScope owner,
            string subject,
            CancellationToken cancellationToken
        ) => Lookup.FindSubjectResourceIdAsync(owner, subject, ScimIdentityResourceTypes.User, cancellationToken);

        private async Task<int> RegisterAsync(
            string subject,
            string account,
            Task gate,
            CancellationToken cancellationToken
        )
        {
            var type = ScimIdentityResourceTypes.User;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    userName = account,
                });

            var input = ScimResourceInputValidator.Parse(bytes, type);
            await gate.WaitAsync(cancellationToken);

            return await ScimBusyRepetition.RunAsync(
                async () =>
                {
                    await using var work = _provider.CreateAsyncScope();
                    var bindings = work.ServiceProvider.GetRequiredService<IScimSubjectCreationStore>();
                    try
                    {
                        await bindings.CreateForSubjectAsync(
                            new ScimProvisioningScope("tenant", "source", account),
                            subject,
                            type,
                            input,
                            cancellationToken);

                        return 201;
                    }
                    catch (ScimProtocolException error) when (!ScimBusyRepetition.IsBusy(error))
                    {
                        return error.Status;
                    }
                },
                cancellationToken);
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
