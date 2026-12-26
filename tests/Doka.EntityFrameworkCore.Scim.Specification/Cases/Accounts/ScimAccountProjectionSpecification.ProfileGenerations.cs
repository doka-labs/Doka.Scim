using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    private const string PreviousFingerprint = "79A024D029C06DC7D75555AFC50DB8A85772E1D1166DEFD5FE77D4255C0B0A41";

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAsync_AnotherUserBasedTypeAfterTheRegisteredUser_KeepsTheRegisteredUsersProfile(
        int databaseLevel,
        int efLevel,
        bool pathOnly
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var selection = TypeSelection.Create(db, pathOnly);
        await selection.CreateRegisteredUserAsync();

        // Act
        await selection.CreateOtherTypeAsync();

        // Assert
        Assert.Equal("authorized-user", (await db.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAsync_AnotherUserBasedTypeFirst_ProducesNoProfileFromIt(
        int databaseLevel,
        int efLevel,
        bool pathOnly
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var selection = TypeSelection.Create(db, pathOnly);

        // Act
        await selection.CreateOtherTypeAsync();

        // Assert
        Assert.NotEqual("employee-only", (await db.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateUserAsync_RegisteredUserAfterAnotherUserBasedType_ProducesItsProfile(
        int databaseLevel,
        int efLevel,
        bool pathOnly
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var selection = TypeSelection.Create(db, pathOnly);
        await selection.CreateOtherTypeAsync();

        // Act
        await selection.CreateRegisteredUserAsync();

        // Assert
        Assert.Equal("authorized-user", (await db.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_SecondUserForAnOwnedProfileWithoutAStatusMapping_Returns409AndRollsBack(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var profile = ManagedProfile(1, ["hr"]);
        var store = ProfileStore(db, profile, ProfileHost(profile));
        await store.CreateUserAsync(Hr, new ScimUserCreate("one", DisplayName: "owner"), TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateUserAsync(
            PartnerHr,
            new ScimUserCreate("two", DisplayName: "competing"),
            TestCancellationToken));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((409, ScimErrorKeywords.Uniqueness), (conflict.Status, conflict.ScimType));

        await using var fresh = Create(database, connection);
        Assert.Equal("owner", (await fresh.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
        Assert.Single(
            await fresh
                .Set<ScimUser>()
                .ToListAsync(TestCancellationToken));

        Assert.Single(
            await fresh
                .Set<ScimManagedProfileField>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_TwoOwnersByPriority_TakesThePreferredSourcesValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var services = PrioritizedProfile(database, db);

        // Act
        await services.Store.CreateUserAsync(
            Csv,
            new ScimUserCreate("one", DisplayName: "preferred"),
            TestCancellationToken);

        await services.Store.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: "fallback"),
            TestCancellationToken);

        // Assert
        Assert.Equal("preferred", await ProfileNameAsync(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_PreferredProfileOwner_FallsBackToTheNextOwner(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var services = PrioritizedProfile(database, db);
        var users = await CreatePrioritizedUsersAsync(services);
        var csvLink = await services.Admin.InspectAsync(Csv, "app", users.Csv, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        // Act
        await services.Admin.DetachAsync(Csv, "app", users.Csv, csvLink.Revision, TestCancellationToken);

        // Assert
        Assert.Equal("fallback", await ProfileNameAsync(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task DetachAsync_LastProfileOwner_ReleasesTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var services = PrioritizedProfile(database, db);
        var users = await CreatePrioritizedUsersAsync(services);
        await DetachLinkAsync(services.Admin, Csv, users.Csv);
        var hrLink = await services.Admin.InspectAsync(Hr, "app", users.Hr, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        // Act
        await services.Admin.DetachAsync(Hr, "app", users.Hr, hrLink.Revision, TestCancellationToken);

        // Assert
        Assert.Null(await ProfileNameAsync(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task SetProfileOverrideAsync_ValueOfTheWrongType_Returns400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var services = PrioritizedProfile(database, db);
        var users = await CreatePrioritizedUsersAsync(services);
        await DetachLinkAsync(services.Admin, Csv, users.Csv);
        await DetachLinkAsync(services.Admin, Hr, users.Hr);
        var revision = await TargetRevisionAsync(services.Admin, Hr, users.Hr);

        // Act
        var error = await Record.ExceptionAsync(() => services.Admin.SetProfileOverrideAsync(
            Hr,
            "app",
            Account,
            "ProfileName",
            new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement(123)),
            revision,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateAsync_GenerationReusedForAnotherUserBasedResourceType_RollsBackTheWrite(
        int databaseLevel,
        int efLevel,
        bool changeOnlyEndpoint
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var original = ManagedProfile(1, ["hr"]);
        var host = ProfileHost(original);
        await ProfileStore(db, original, host)
            .CreateUserAsync(Hr, new ScimUserCreate("one", DisplayName: "original"), TestCancellationToken);

        var employee = new ScimResourceTypeDefinition(
            changeOnlyEndpoint
                ? "User"
                : "Employee",
            "/Employees",
            ScimIdentitySchemas.User);

        var writeType = changeOnlyEndpoint
            ? ScimIdentityResourceTypes.User
            : employee;

        var projection = new ScimProfileMap<LocalAccount>(employee, "profile", "1")
            .Text("displayName", target => target.ProfileName)
            .Compile();

        var changed = ProfileStore(
            db,
            new ScimManagedProfile<LocalAccount>("tenant", "app", 1, projection, original.Owners),
            host);

        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { employee.BaseSchema.Id },
                    userName = "employee",
                    displayName = "unapproved",
                }),
            writeType);

        // Act
        var error = await Record.ExceptionAsync(() => changed.CreateAsync(
            PartnerHr,
            writeType,
            input,
            TestCancellationToken));

        // Assert
        Assert.Contains(
            "generation",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.OrdinalIgnoreCase);

        await using var fresh = Create(database, connection);
        Assert.Equal("original", (await fresh.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
        Assert.Single(
            await fresh
                .Set<ScimUser>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_RemovalOrOverrideBehaviorChangedWithinAGeneration_RollsBackTheWrite(
        int databaseLevel,
        int efLevel,
        bool addOverride
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var original = ManagedProfile(1, ["hr"], keepOnRemoval: true);
        var host = ProfileHost(original);
        await using var first = ProfileServices.Start(database, original, host, false, db);
        var user = await first.Store.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: "retained"),
            TestCancellationToken);

        var projection = new ScimProfileMap<LocalAccount>(ScimIdentityResourceTypes.User, "profile", "1")
            .Text(
                "displayName",
                target => target.ProfileName,
                keepOnRemoval: addOverride,
                localOverride: addOverride
                    ? _ => new ScimLocalOverride<string?>(true, "local")
                    : null)
            .Compile();

        var policy = new ScimManagedProfile<LocalAccount>("tenant", "app", 1, projection, original.Owners);
        await using var second = ProfileServices.Start(database, policy, host, false, db);

        // Act
        var error = await Record.ExceptionAsync(() => Replace(
            second.Store,
            Hr,
            ScimIdentityResourceTypes.User,
            user.Id,
            new JsonObject { ["userName"] = "one" }));

        // Assert
        Assert.Contains(
            "generation",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.OrdinalIgnoreCase);

        await using var fresh = Create(database, connection);
        Assert.Equal("retained", (await fresh.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
        var source = await CreateStore(fresh)
            .GetAsync(Hr, ScimIdentityResourceTypes.User, user.Id, TestCancellationToken);

        Assert.NotNull(source);
        Assert.Equal(
            "retained",
            source
                .Resource
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_EarlierPolicyFingerprint_RequiresAReconciliation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var earlier = await EarlierFingerprint.StartAsync(database, db);

        // Act
        var error = await Record.ExceptionAsync(() => Replace(
            earlier.First.Store,
            Hr,
            ScimIdentityResourceTypes.User,
            earlier.User,
            new JsonObject { ["userName"] = "one" }));

        // Assert
        Assert.Contains(
            "generation",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_EarlierPolicyFingerprint_KeepsTheLocalOverride(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var earlier = await EarlierFingerprint.StartAsync(database, db);
        var rejected = await Record.ExceptionAsync(() => Replace(
            earlier.First.Store,
            Hr,
            ScimIdentityResourceTypes.User,
            earlier.User,
            new JsonObject { ["userName"] = "one" }));

        RequireOutcome(true, rejected is InvalidOperationException);
        await using var next = ProfileServices.Start(database, ManagedProfile(2, ["hr"]), earlier.Host, false, db);

        // Act
        await next.Admin.ReconcileAsync(Hr, "app", Account, earlier.Revision, TestCancellationToken);

        // Assert
        var field = await next.Admin.InspectProfileAsync(Hr, "app", Account, "ProfileName", TestCancellationToken);
        Assert.NotNull(field);
        Assert.Equal("source", field.Desired?.GetString());
        Assert.Equal("manual", field.Effective?.GetString());
        Assert.Equal("manual", await ProfileNameAsync(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_GenerationReusedForAnotherOwner_RollsBackTheNewSourceAndKeepsTheField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var original = ManagedProfile(1, ["hr"]);
        var host = ProfileHost(original);
        await using var one = ProfileServices.Start(database, original, host, false, db);
        await one.Store.CreateUserAsync(Hr, new ScimUserCreate("one", DisplayName: "original"), TestCancellationToken);
        await using var changed = ProfileServices.Start(database, ManagedProfile(1, ["csv"]), host, false, db);

        // Act
        var error = await Record.ExceptionAsync(() => changed.Store.CreateUserAsync(
            Csv,
            new ScimUserCreate("one", DisplayName: "unapproved"),
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var fresh = Create(database, connection);
        Assert.Equal("original", (await fresh.Accounts.SingleAsync(TestCancellationToken)).ProfileName);
        Assert.Single(
            await fresh
                .Set<ScimUser>()
                .ToListAsync(TestCancellationToken));
    }

    /// <summary>A store whose account mapping has no status source and maps only the given profile.</summary>
    private static EfScimStore<Db> ProfileStore(
        Db db,
        ScimManagedProfile<LocalAccount> profile,
        Host host
    ) => CreateStore(
        db,
        new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, null, []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System)
        {
            Profile = new ScimManagedProfileMapping<Db, LocalAccount>(profile),
        });

    /// <summary>
    /// A profile that both sources own, where the CSV source takes priority and can release explicitly.
    /// </summary>
    private static ProfileServices PrioritizedProfile(
        ScimTestDatabase database,
        Db db
    )
    {
        var map = ManagedProfile(1, ["hr"])
            .Projection;

        var owner = new ScimProfileOwner(
            "ProfileName",
            ["csv", "hr"],
            inputs =>
            {
                var selected = inputs
                    .Select((input, index) => (input.Source, Index: index))
                    .OrderBy(pair => pair.Source == "csv"
                        ? 0
                        : 1)
                    .First();

                return new ScimProfileChoice(inputs[selected.Index].Value, [selected.Index]);
            },
            true);

        var host = new Host
        {
            Automatic = true,
            Profile = map,
        };

        return ProfileServices.Start(
            database,
            new ScimManagedProfile<LocalAccount>("tenant", "app", 1, map, [owner]),
            host,
            false,
            db);
    }

    private static async Task<(string Csv, string Hr)> CreatePrioritizedUsersAsync(
        ProfileServices services
    )
    {
        var csv = await services.Store.CreateUserAsync(
            Csv,
            new ScimUserCreate("one", DisplayName: "preferred"),
            TestCancellationToken);

        var hr = await services.Store.CreateUserAsync(
            Hr,
            new ScimUserCreate("one", DisplayName: "fallback"),
            TestCancellationToken);

        return (csv.Id, hr.Id);
    }

    private static async Task DetachLinkAsync(
        ScimAccountAdministration<Db> admin,
        ScimProvisioningScope scope,
        string user
    )
    {
        var link = await admin.InspectAsync(scope, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged link is missing.");

        await admin.DetachAsync(scope, "app", user, link.Revision, TestCancellationToken);
    }

    /// <summary>
    /// A store whose profile accepts only users of its registered type, beside a user-based alias that either is a
    /// distinct type or the registered type under another endpoint written by a source that does not own the field.
    /// </summary>
    private sealed class TypeSelection
    {
        private readonly ScimResourceTypeDefinition _alias;
        private readonly ScimProvisioningScope _aliasScope;
        private readonly EfScimStore<Db> _store;

        private TypeSelection(
            EfScimStore<Db> store,
            ScimResourceTypeDefinition alias,
            ScimProvisioningScope aliasScope
        )
        {
            _store = store;
            _alias = alias;
            _aliasScope = aliasScope;
        }

        internal static TypeSelection Create(
            Db db,
            bool pathOnly
        )
        {
            var profile = ManagedProfile(1, ["hr"]);
            var alias = new ScimResourceTypeDefinition("Employee", "/Employees", ScimIdentitySchemas.User);
            var aliasScope = PartnerHr;
            if (pathOnly)
            {
                var owner = new ScimProfileOwner(
                    "ProfileName",
                    ["csv", "hr"],
                    inputs => new ScimProfileChoice(inputs[0].Value, [0]));

                profile = new ScimManagedProfile<LocalAccount>("tenant", "app", 1, profile.Projection, [owner]);
                alias = new ScimResourceTypeDefinition("User", "/users", ScimIdentitySchemas.User);
                aliasScope = Csv;
            }

            return new TypeSelection(ProfileStore(db, profile, ProfileHost(profile)), alias, aliasScope);
        }

        internal Task<ScimStoredResource> CreateRegisteredUserAsync() => _store.CreateUserAsync(
            Hr,
            new ScimUserCreate("user", DisplayName: "authorized-user"),
            TestCancellationToken);

        internal Task<ScimResourceSnapshot> CreateOtherTypeAsync()
        {
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { _alias.BaseSchema.Id },
                        userName = "employee",
                        displayName = "employee-only",
                    }),
                _alias);

            return _store.CreateAsync(_aliasScope, _alias, input, TestCancellationToken);
        }
    }

    /// <summary>
    /// A user under a local override whose stored field carries the fingerprint of an earlier policy.
    /// </summary>
    private sealed class EarlierFingerprint : IAsyncDisposable
    {
        private EarlierFingerprint(
            Host host,
            ProfileServices first,
            string user,
            long revision
        )
        {
            Host = host;
            First = first;
            User = user;
            Revision = revision;
        }

        internal Host Host { get; }

        internal ProfileServices First { get; }

        internal string User { get; }

        internal long Revision { get; }

        public ValueTask DisposeAsync() => First.DisposeAsync();

        internal static async Task<EarlierFingerprint> StartAsync(
            ScimTestDatabase database,
            Db db
        )
        {
            var original = ManagedProfile(1, ["hr"]);
            var host = ProfileHost(original);
            var first = ProfileServices.Start(database, original, host, false, db);
            var id = (await first.Store.CreateUserAsync(
                Hr,
                new ScimUserCreate("one", DisplayName: "source"),
                TestCancellationToken)).Id;

            var revision = await first.Admin.SetProfileOverrideAsync(
                Hr,
                "app",
                Account,
                "ProfileName",
                new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("manual")),
                await TargetRevisionAsync(first.Admin, Hr, id),
                TestCancellationToken);

            var earlierPolicy = $"UPDATE {database.QuoteIdentifier("Ac_ScimManagedProfileFields")} "
                + $"SET {database.QuoteIdentifier("PolicyFingerprint")} = {{0}}";

            RequireOutcome(
                1,
                await db.Database.ExecuteSqlRawAsync(earlierPolicy, [PreviousFingerprint], TestCancellationToken));

            db.ChangeTracker.Clear();

            return new EarlierFingerprint(host, first, id, revision);
        }
    }
}
