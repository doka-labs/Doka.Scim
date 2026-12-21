using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, null, "local-baseline")]
    [DatabaseLines(true, null, "local-baseline")]
    [DatabaseLines(false, "A", "A")]
    [DatabaseLines(true, "A", "A")]
    [DatabaseLines(false, "A", "A", QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(false, "A", "A", QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task SetProfileOverrideAsync_ReleasedAfterTheRetainedSourceValueWasRemoved_RestoresTheAuthorizedValue(
        int databaseLevel,
        int efLevel,
        bool shared,
        string? original,
        string released,
        QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        db.ChangeTracker.QueryTrackingBehavior = tracking;
        var profile = ManagedProfile(1, ["hr"], keepOnRemoval: true);
        await using var services = ProfileServices.Start(database, profile, ProfileHost(profile), shared, db);
        var id = (await services.Store.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: original),
            TestCancellationToken)).Id;

        // Act
        // WHY: The release is a state sequence: an override is set, the source then removes its retained value, and
        // only the release of the override afterwards may restore the authorized value without a SCIM write.
        await services.Admin.SetProfileOverrideAsync(
            Hr,
            "app",
            Account,
            "ProfileName",
            new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("Admin")),
            await TargetRevisionAsync(services.Admin, Hr, id),
            TestCancellationToken);

        await Replace(services.Store, Hr, ScimIdentityResourceTypes.User, id, Untitled("changed"));
        var authoritative = await services.Store.GetAsync(Hr, ScimIdentityResourceTypes.User, id, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        var overridden = await ProfileNameAsync(db);
        var field = await services.Admin.InspectProfileAsync(Hr, "app", Account, "ProfileName", TestCancellationToken);
        await services.Admin.SetProfileOverrideAsync(
            Hr,
            "app",
            Account,
            "ProfileName",
            default,
            await TargetRevisionAsync(services.Admin, Hr, id),
            TestCancellationToken);

        // Assert
        Assert.False(authoritative.Resource.TryGetProperty("displayName", out _));
        Assert.Equal("Admin", overridden);
        Assert.NotNull(field);
        Assert.True(field.Managed);
        Assert.Equal(original, field.Desired?.GetString());
        Assert.Equal(released, await ProfileNameAsync(db));
        var after = await services.Store.GetAsync(Hr, ScimIdentityResourceTypes.User, id, TestCancellationToken);
        Assert.NotNull(after);
        Assert.Equal(authoritative.Revision, after.Revision);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task InspectProfileAsync_RetainedSourceValueAfterItsRemoval_KeepsTheOriginalOrigin(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var profile = ManagedProfile(1, ["hr"], keepOnRemoval: true);
        await using var services = ProfileServices.Start(database, profile, ProfileHost(profile), shared, db);
        var id = (await services.Store.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: "A"),
            TestCancellationToken)).Id;

        var produced =
            await services.Admin.InspectProfileAsync(Hr, "app", Account, "ProfileName", TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged field is missing.");

        await services.Admin.SetProfileOverrideAsync(
            Hr,
            "app",
            Account,
            "ProfileName",
            new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("Admin")),
            await TargetRevisionAsync(services.Admin, Hr, id),
            TestCancellationToken);

        await Replace(services.Store, Hr, ScimIdentityResourceTypes.User, id, Untitled("changed"));

        // Act
        var field = await services.Admin.InspectProfileAsync(Hr, "app", Account, "ProfileName", TestCancellationToken);

        // Assert
        Assert.NotNull(field);
        Assert.Equal(produced.Origins.Single(), Assert.Single(field.Origins));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateUserAsync_UsersOfTwoSources_TakesTheProfileFromTheOwningSource(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var first = ManagedProfile(1, ["hr"]);
        await using var services = ProfileServices.Start(database, first, ProfileHost(first), shared, db);

        // Act
        await services.Store.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: "first"),
            TestCancellationToken);

        await services.Store.CreateUserAsync(
            Csv,
            new ScimUserCreate("one", DisplayName: "second"),
            TestCancellationToken);

        // Assert
        Assert.Equal("first", await ProfileNameAsync(db));
        var held = await services.Admin.InspectProfileAsync(Hr, "app", Account, "ProfileName", TestCancellationToken);
        Assert.NotNull(held);
        Assert.Equal(
            "hr",
            Assert.Single(held.Origins)
                .Source);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SetProfileOverrideAsync_NullOverride_ClearsTheProfileValue(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var owners = await TwoProfileOwners.StartAsync(database, db, shared);

        // Act
        await owners.SetNullOverrideAsync();

        // Assert
        Assert.Null(await ProfileNameAsync(db));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_OwnerChangesUnderANullOverride_KeepsTheOverrideAndTracksTheDesiredValue(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var owners = await TwoProfileOwners.StartAsync(database, db, shared);
        await owners.SetNullOverrideAsync();

        // Act
        await owners.RenameHrAsync();

        // Assert
        var overridden = await owners.First.Admin.InspectProfileAsync(
            Hr,
            "app",
            Account,
            "ProfileName",
            TestCancellationToken);

        Assert.NotNull(overridden);
        Assert.True(overridden.HasOverride);
        Assert.Equal(JsonValueKind.Null, overridden.Effective?.ValueKind);
        Assert.Equal("current", overridden.Desired?.GetString());
        var underlying = await owners.First.Store.GetAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            owners.HrId,
            TestCancellationToken);

        Assert.NotNull(underlying);
        Assert.Equal(
            "current",
            underlying
                .Resource
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task AdvanceAsync_ProfileOwnerSwitchedToAnotherSource_MovesTheOriginAndKeepsTheOverride(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var owners = await TwoProfileOwners.StartAsync(database, db, shared);
        await owners.SetNullOverrideAsync();
        await owners.RenameHrAsync();
        await using var switched = owners.StartSecondGeneration();
        var preview = await switched.Admin.PreviewAsync(Hr, "app", Account, TestCancellationToken);
        var target = ScimAccountRecoveryTargets.Reconcile("app", preview);
        var intent = new ScimResumeIntent(Guid.NewGuid(), "switch-owner", [target]);
        var recovery = new EfScimManagementRecovery<Db>(
            switched.Store,
            switched.Services.GetServices<IScimRecoveryArea<Db>>());

        // Act
        // WHY: Approving the owner switch is the accepted intent followed by its advance; the advance applies it.
        await recovery.AcceptAsync(Hr, intent, TestCancellationToken);
        var result = await recovery.AdvanceAsync(Hr, intent.OperationId, target, TestCancellationToken);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, result.State);
        var changed = await switched.Admin.InspectProfileAsync(
            Csv,
            "app",
            Account,
            "ProfileName",
            TestCancellationToken);

        Assert.NotNull(changed);
        Assert.Equal(
            "csv",
            Assert.Single(changed.Origins)
                .Source);

        Assert.Equal("second", changed.Desired?.GetString());
        Assert.Null(await ProfileNameAsync(db));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SetProfileOverrideAsync_ClearedAfterTheOwnerSwitch_AppliesTheNewOwnersValue(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var owners = await TwoProfileOwners.StartAsync(database, db, shared);
        await using var switched = await owners.ArrangeSwitchedOwnerAsync();
        var revision = await TargetRevisionAsync(switched.Admin, Csv, owners.CsvId);

        // Act
        await switched.Admin.SetProfileOverrideAsync(
            Csv,
            "app",
            Account,
            "ProfileName",
            default,
            revision,
            TestCancellationToken);

        // Assert
        Assert.Equal("second", await ProfileNameAsync(db));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task DetachAsync_LinkOfTheNewProfileOwner_ReleasesTheFieldAndKeepsItsValue(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var owners = await TwoProfileOwners.StartAsync(database, db, shared);
        await using var switched = await owners.ArrangeSwitchedOwnerAsync();
        var hrRevision = (await owners.First.Store.GetAsync(
                Hr,
                ScimIdentityResourceTypes.User,
                owners.HrId,
                TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.")).Revision;

        var current = await switched.Admin.InspectAsync(Csv, "app", owners.CsvId, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        await switched.Admin.SetProfileOverrideAsync(
            Csv,
            "app",
            Account,
            "ProfileName",
            default,
            current.TargetRevision ?? throw new InvalidOperationException("The link has no target revision."),
            TestCancellationToken);

        // Act
        await switched.Admin.DetachAsync(Csv, "app", owners.CsvId, current.Revision, TestCancellationToken);

        // Assert
        var released = await switched.Admin.InspectProfileAsync(
            Csv,
            "app",
            Account,
            "ProfileName",
            TestCancellationToken);

        Assert.NotNull(released);
        Assert.False(released.Managed);
        Assert.Equal(
            "csv",
            Assert.Single(released.Origins)
                .Source);

        Assert.Equal("second", await ProfileNameAsync(db));
        var hr = await owners.First.Store.GetAsync(
            Hr,
            ScimIdentityResourceTypes.User,
            owners.HrId,
            TestCancellationToken);

        Assert.NotNull(hr);
        Assert.Equal(hrRevision, hr.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_NewOwnerWithoutAValue_InheritsNoRetainedDesiredValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var owner = await ValuelessOwner.StartAsync(database, db);

        // Act
        await owner.Second.Admin.ReconcileAsync(Csv, "app", Account, owner.Revision, TestCancellationToken);

        // Assert
        var field = await owner.Second.Admin.InspectProfileAsync(
            Csv,
            "app",
            Account,
            "ProfileName",
            TestCancellationToken);

        Assert.NotNull(field);
        Assert.Null(field.Desired);
        Assert.Equal(
            "csv",
            Assert.Single(field.Origins)
                .Source);

        Assert.Equal("Admin", field.Effective?.GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SetProfileOverrideAsync_ClearedForAnOwnerWithoutAValue_RestoresTheLocalBaseline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var owner = await ValuelessOwner.StartAsync(database, db);
        await owner.Second.Admin.ReconcileAsync(Csv, "app", Account, owner.Revision, TestCancellationToken);
        var revision = await TargetRevisionAsync(owner.Second.Admin, Hr, owner.HrId);

        // Act
        await owner.Second.Admin.SetProfileOverrideAsync(
            Csv,
            "app",
            Account,
            "ProfileName",
            default,
            revision,
            TestCancellationToken);

        // Assert
        Assert.Equal("local-baseline", await ProfileNameAsync(db));
    }

    internal static async Task DispatchToRecipientAsync<TTarget, TReceiver>(
        ScimTestDatabase database,
        ScimManagedProfile<TTarget> profile,
        TReceiver receiver,
        ScimAccountIdentity target,
        Func<Task> afterCommit,
        bool exerciseOverrideRelease = false,
        string? original = "fresh source"
    )
        where TTarget : class
        where TReceiver : class, IScimTargetReceiver
    {
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>()
            .AddSingleton(TimeProvider.System)
            .AddScoped<EfScimStore<Db>>()
            .AddSingleton(
                new Host
                {
                    Automatic = true,
                    Identity = target,
                })
            .AddSingleton(receiver)
            .AddScimDurableAccountProjection<Db, Host, TReceiver>(
                new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
                "idp")
            .AddScimManagedProfile<Db, TTarget>(profile);

        await using var provider = services.BuildServiceProvider();
        using var access = provider.CreateScope();
        var writer = access.ServiceProvider.GetRequiredService<EfScimStore<Db>>();
        var user = await writer.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: original),
            TestCancellationToken);

        await afterCommit();
        var dispatcher = access
            .ServiceProvider
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(access.ServiceProvider);

        RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));
        if (exerciseOverrideRelease)
        {
            var admin = access.ServiceProvider.GetRequiredService<ScimAccountAdministration<Db>>();
            var field = profile.Owners.Single()
                .Destination;

            await admin.SetProfileOverrideAsync(
                Hr,
                "app",
                target,
                field,
                new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("Admin")),
                await TargetRevisionAsync(admin, Hr, user.Id),
                TestCancellationToken);

            RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));
            await Replace(writer, Hr, ScimIdentityResourceTypes.User, user.Id, Untitled("changed"));
            RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));
            await admin.SetProfileOverrideAsync(
                Hr,
                "app",
                target,
                field,
                default,
                await TargetRevisionAsync(admin, Hr, user.Id),
                TestCancellationToken);

            RequireOutcome(ScimDeliveryProgress.Confirmed, await dispatcher.DispatchAsync(TestCancellationToken));
        }
    }

    private static ScimManagedProfile<LocalAccount> ManagedProfile(
        long generation,
        string[] sources,
        bool keepOnRemoval = false,
        string mappingId = "profile"
    )
    {
        var map = new ScimProfileMap<LocalAccount>(
                ScimIdentityResourceTypes.User,
                mappingId,
                generation.ToString(CultureInfo.InvariantCulture))
            .Text("displayName", row => row.ProfileName, keepOnRemoval)
            .Compile();

        return new ScimManagedProfile<LocalAccount>(
            "tenant",
            "app",
            generation,
            map,
            [new ScimProfileOwner("ProfileName", sources)]);
    }

    private static ServiceCollection CreateServices(
        ScimTestDatabase database,
        ScimManagedProfile<LocalAccount> profile,
        Host host,
        bool shared,
        Db db,
        Receiver? receiver = null
    )
    {
        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<EfScimStore<Db>>();
        services.AddSingleton(host);
        var policy =
            new ScimAccountPolicy("tenant", "app", profile.Generation, "hr", []) { LinkedTenants = ["partner"] };

        if (receiver is not null)
        {
            services.AddSingleton(receiver);
            services.AddScimDurableAccountProjection<Db, Host, Receiver>(policy, "account-admin");
        }
        else if (shared)
        {
            services.AddScimSharedAccountProjection<Db, Db, Host>(
                policy,
                (_, conn, opts) => database.UseHost(opts, conn));
        }
        else
        {
            services.AddScimAccountProjection<Db, Host>(policy);
        }

        services.AddScimManagedProfile<Db, LocalAccount>(profile);

        return services;
    }

    private static Host ProfileHost(
        ScimManagedProfile<LocalAccount> profile
    ) => new()
    {
        Automatic = true,
        Profile = profile.Projection,
    };

    private static JsonObject Untitled(
        string title
    ) => new()
    {
        ["userName"] = "one",
        ["title"] = title,
    };

    private static async Task<string?> ProfileNameAsync(
        Db db
    ) => (await db
        .Accounts
        .AsNoTracking()
        .SingleAsync(TestCancellationToken)).ProfileName;

    private static async Task<long> TargetRevisionAsync(
        ScimAccountAdministration<Db> admin,
        ScimProvisioningScope scope,
        string user
    )
    {
        var link = await admin.InspectAsync(scope, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        return link.TargetRevision ?? throw new InvalidOperationException("The link has no target revision.");
    }

    /// <summary>The services of one profile generation and the scope the case resolves them from.</summary>
    private sealed class ProfileServices : IAsyncDisposable
    {
        private readonly IServiceScope _access;
        private readonly ServiceProvider _provider;

        private ProfileServices(
            ServiceProvider provider
        )
        {
            _provider = provider;
            _access = provider.CreateScope();
        }

        internal IServiceProvider Services => _access.ServiceProvider;

        internal EfScimStore<Db> Store => Services.GetRequiredService<EfScimStore<Db>>();

        internal ScimAccountAdministration<Db> Admin => Services.GetRequiredService<ScimAccountAdministration<Db>>();

        internal IScimDeliveryDispatcher Dispatcher => Services
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(Services);

        public ValueTask DisposeAsync()
        {
            _access.Dispose();
            return _provider.DisposeAsync();
        }

        internal static ProfileServices Start(
            ScimTestDatabase database,
            ScimManagedProfile<LocalAccount> profile,
            Host host,
            bool shared,
            Db db,
            Receiver? receiver = null
        ) => new(
            CreateServices(database, profile, host, shared, db, receiver)
                .BuildServiceProvider());
    }

    /// <summary>
    /// A profile owned by the HR source with users of both sources; the second generation moves the ownership to
    /// the CSV source.
    /// </summary>
    private sealed class TwoProfileOwners : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly Db _db;
        private readonly Host _host;
        private readonly bool _shared;

        private TwoProfileOwners(
            ScimTestDatabase database,
            Db db,
            bool shared,
            Host host,
            ProfileServices first
        )
        {
            _database = database;
            _db = db;
            _shared = shared;
            _host = host;
            First = first;
        }

        internal ProfileServices First { get; }

        internal string HrId { get; private set; } = "";

        internal string CsvId { get; private set; } = "";

        public ValueTask DisposeAsync() => First.DisposeAsync();

        internal static async Task<TwoProfileOwners> StartAsync(
            ScimTestDatabase database,
            Db db,
            bool shared
        )
        {
            var profile = ManagedProfile(1, ["hr"]);
            var host = ProfileHost(profile);
            var owners = new TwoProfileOwners(
                database,
                db,
                shared,
                host,
                ProfileServices.Start(database, profile, host, shared, db));

            owners.HrId = (await owners.First.Store.CreateUserAsync(
                Hr,
                new ScimUserCreate("one", DisplayName: "first"),
                TestCancellationToken)).Id;

            owners.CsvId = (await owners.First.Store.CreateUserAsync(
                Csv,
                new ScimUserCreate("one", DisplayName: "second"),
                TestCancellationToken)).Id;

            return owners;
        }

        internal async Task SetNullOverrideAsync() => await First.Admin.SetProfileOverrideAsync(
            Hr,
            "app",
            Account,
            "ProfileName",
            new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement<object?>(null)),
            await TargetRevisionAsync(First.Admin, Hr, HrId),
            TestCancellationToken);

        internal Task<ScimResourceSnapshot> RenameHrAsync() => Replace(
            First.Store,
            Hr,
            ScimIdentityResourceTypes.User,
            HrId,
            new JsonObject
            {
                ["userName"] = "one",
                ["displayName"] = "current",
            });

        /// <summary>Starts the services of the generation whose profile the CSV source owns.</summary>
        internal ProfileServices StartSecondGeneration()
        {
            var second = ManagedProfile(2, ["csv"]);
            _host.Profile = second.Projection;

            return ProfileServices.Start(_database, second, _host, _shared, _db);
        }

        /// <summary>Sets the null override, renames the HR user and approves the switch to the CSV owner.</summary>
        internal async Task<ProfileServices> ArrangeSwitchedOwnerAsync()
        {
            await SetNullOverrideAsync();
            await RenameHrAsync();
            var switched = StartSecondGeneration();
            var preview = await switched.Admin.PreviewAsync(Hr, "app", Account, TestCancellationToken);

            var target = ScimAccountRecoveryTargets.Reconcile("app", preview);
            var intent = new ScimResumeIntent(Guid.NewGuid(), "switch-owner", [target]);
            var recovery = new EfScimManagementRecovery<Db>(
                switched.Store,
                switched.Services.GetServices<IScimRecoveryArea<Db>>());

            await recovery.AcceptAsync(Hr, intent, TestCancellationToken);
            var result = await recovery.AdvanceAsync(Hr, intent.OperationId, target, TestCancellationToken);

            RequireOutcome(ScimResumeState.Confirmed, result.State);

            return switched;
        }
    }

    /// <summary>
    /// A retained HR profile value under an override, a CSV user without a value and the generation that moves the
    /// ownership to the CSV source.
    /// </summary>
    private sealed class ValuelessOwner : IAsyncDisposable
    {
        private ValuelessOwner(
            ProfileServices first,
            ProfileServices second,
            string hr,
            long revision
        )
        {
            First = first;
            Second = second;
            HrId = hr;
            Revision = revision;
        }

        private ProfileServices First { get; }

        internal ProfileServices Second { get; }

        internal string HrId { get; }

        internal long Revision { get; }

        public async ValueTask DisposeAsync()
        {
            await Second.DisposeAsync();
            await First.DisposeAsync();
        }

        internal static async Task<ValuelessOwner> StartAsync(
            ScimTestDatabase database,
            Db db
        )
        {
            var original = ManagedProfile(1, ["hr"], keepOnRemoval: true);
            var host = ProfileHost(original);
            var first = ProfileServices.Start(database, original, host, false, db);
            var hr = await first.Store.CreateUserAsync(
                Hr,
                new ScimUserCreate("one", DisplayName: "hr-only"),
                TestCancellationToken);

            await first.Store.CreateUserAsync(Csv, new ScimUserCreate("one"), TestCancellationToken);

            var revision = await first.Admin.SetProfileOverrideAsync(
                Hr,
                "app",
                Account,
                "ProfileName",
                new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("Admin")),
                await TargetRevisionAsync(first.Admin, Hr, hr.Id),
                TestCancellationToken);

            var next = ManagedProfile(2, ["csv"], keepOnRemoval: true, mappingId: "csv-profile");
            host.Profile = next.Projection;

            return new ValuelessOwner(first, ProfileServices.Start(database, next, host, false, db), hr.Id, revision);
        }
    }
}
