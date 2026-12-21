using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    private static readonly ManagerReader s_reportsTo = new(
        "tenant",
        "admin",
        "reports-to",
        "hr",
        "User",
        "v1",
        "app",
        1);

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_ManagerChangesWithAGrant_ShowsOnlyTheNamesOfGrantedReadableManagers(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var managers = await ManagerSequence.ArrangeAsync(db);
        var capability = new ManagerGrant(managers.Denied);
        var services = ManagerServices(database, db, shared, ManagerNameProfile());
        services.AddSingleton<IScimProfileManagerAccess>(capability);
        await using var provider = services.BuildServiceProvider();
        using var lifetime = provider.CreateScope();

        // Act
        // WHY: The manager sequence is a state sequence: each replacement starts from the profile the previous one
        // left, so a hidden, foreign or unreadable manager must clear the name and a granted one must restore it.
        var observed = await managers.RunAsync(db, lifetime.ServiceProvider);

        // Assert
        Assert.Equal(
            ["First Manager", "Second Manager", "Renamed Manager", null, null, null, "First Manager", null],
            observed.Select(step => step.ProfileName));

        Assert.All(observed, step => Assert.True(step.LocalRight));
        Assert.Contains(managers.First, capability.Calls.Select(call => call.Manager));
        Assert.Contains(managers.Second, capability.Calls.Select(call => call.Manager));
        Assert.All(
            capability.Calls,
            call => Assert.Equal((managers.Employee, s_reportsTo), (call.Employee, call.Reader)));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_ManagerChangesWithoutAGrant_ShowsNoManagerName(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var managers = await ManagerSequence.ArrangeAsync(db);
        await using var provider = ManagerServices(database, db, shared, ManagerNameProfile())
            .BuildServiceProvider();

        using var lifetime = provider.CreateScope();

        // Act
        // WHY: The same state sequence as with a grant; without one, no step may reveal a manager name.
        var observed = await managers.RunAsync(db, lifetime.ServiceProvider);

        // Assert
        Assert.All(
            observed,
            step =>
            {
                Assert.Null(step.ProfileName);
                Assert.True(step.LocalRight);
            });
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateAsync_ProfileOfTheWholeManager_ResolvesTheNameThroughTheGrant(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var manager = await CreateManagerAsync(db);
        var capability = new ManagerGrant("unrelated");
        await using var provider = ManagerServices(database, db, shared, ManagerFieldProfile(wholeManager: true))
            .AddSingleton<IScimProfileManagerAccess>(capability)
            .BuildServiceProvider();

        using var lifetime = provider.CreateScope();

        // Act
        var employee = await CreateEmployeeOfAsync(lifetime.ServiceProvider, manager);

        // Assert
        Assert.Equal("First Manager", await ProfileNameAsync(db));
        Assert.NotEmpty(capability.Calls);
        Assert.All(
            capability.Calls,
            call => Assert.Equal((employee, manager, s_reportsTo), (call.Employee, call.Manager, call.Reader)));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CreateAsync_ProfileOfTheManagerValue_StoresTheIdWithoutResolvingTheName(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var manager = await CreateManagerAsync(db);
        var capability = new ManagerGrant("unrelated");
        await using var provider = ManagerServices(database, db, shared, ManagerFieldProfile(wholeManager: false))
            .AddSingleton<IScimProfileManagerAccess>(capability)
            .BuildServiceProvider();

        using var lifetime = provider.CreateScope();

        // Act
        await CreateEmployeeOfAsync(lifetime.ServiceProvider, manager);

        // Assert
        Assert.Equal(manager, await ProfileNameAsync(db));
        Assert.Empty(capability.Calls);
    }

    private static ScimManagedProfile<LocalAccount> ManagerNameProfile()
    {
        var map = new ScimProfileMap<LocalAccount>(ScimIdentityResourceTypes.User, "reports-to", "v1")
            .Text(ScimAccountProjectionValues.Enterprise + ":manager.displayName", row => row.ProfileName)
            .Compile();

        return new ScimManagedProfile<LocalAccount>(
            "tenant",
            "app",
            1,
            map,
            [new ScimProfileOwner("ProfileName", ["hr"])]);
    }

    /// <summary>A profile of the whole manager, read for its name, or of the manager value only.</summary>
    private static ScimManagedProfile<LocalAccount> ManagerFieldProfile(
        bool wholeManager
    )
    {
        var source = ScimAccountProjectionValues.Enterprise + ":manager";
        var builder = new ScimProfileMap<LocalAccount>(ScimIdentityResourceTypes.User, "reports-to", "v1");
        var projection = wholeManager
            ? builder
                .Convert(
                    source,
                    row => row.ProfileName,
                    value => value.TryGetProperty("displayName", out var name)
                        ? name.GetString()
                        : null)
                .Compile()
            : builder
                .Text(source + ".value", row => row.ProfileName)
                .Compile();

        return new ScimManagedProfile<LocalAccount>(
            "tenant",
            "app",
            1,
            projection,
            [new ScimProfileOwner("ProfileName", ["hr"])]);
    }

    private static ServiceCollection ManagerServices(
        ScimTestDatabase database,
        Db db,
        bool shared,
        ScimManagedProfile<LocalAccount> profile
    ) => CreateServices(database, profile, ProfileHost(profile), shared, db);

    private static async Task<string> CreateManagerAsync(
        Db db
    ) => (await CreateStore(db)
        .CreateUserAsync(Hr, new ScimUserCreate("lead", DisplayName: "First Manager"), TestCancellationToken)).Id;

    /// <summary>Creates an employee whose manager carries a name the client supplied beside the manager id.</summary>
    private static async Task<string> CreateEmployeeOfAsync(
        IServiceProvider services,
        string manager
    )
    {
        var type = ScimIdentityResourceTypes.User;
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { type.BaseSchema.Id, ScimAccountProjectionValues.Enterprise },
                    ["userName"] = "employee",
                    [ScimAccountProjectionValues.Enterprise] = new
                    {
                        manager = new
                        {
                            value = manager,
                            displayName = "client-supplied",
                        },
                    },
                }),
            type);

        var employee = await services
            .GetRequiredService<EfScimStore<Db>>()
            .CreateAsync(Hr, type, input, TestCancellationToken);

        return employee
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged employee has no id.");
    }

    /// <summary>The fields a manager grant receives that do not depend on the employee or the manager.</summary>

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ManagerReader(
        string Tenant,
        string Actor,
        string MappingId,
        string Source,
        string ManagerType,
        string MappingGeneration,
        string? Target,
        long? TargetGeneration
    );

    /// <summary>The local profile name and local right after one step of the manager sequence.</summary>
    private sealed record ManagerStep(
        string? ProfileName,
        bool LocalRight
    );

    /// <summary>
    /// Three managers of the HR source, one of them hidden by the grant, and a manager of another source; the run
    /// moves an employee between them and reads the local account after each step.
    /// </summary>
    private sealed class ManagerSequence
    {
        private ManagerSequence(
            string first,
            string second,
            string denied,
            string foreign
        )
        {
            First = first;
            Second = second;
            Denied = denied;
            Foreign = foreign;
        }

        internal string First { get; }

        internal string Second { get; }

        internal string Denied { get; }

        private string Foreign { get; }

        internal string Employee { get; private set; } = "";

        internal static async Task<ManagerSequence> ArrangeAsync(
            Db db
        )
        {
            var bare = CreateStore(db);
            var first = await bare.CreateUserAsync(
                Hr,
                new ScimUserCreate("lead-a", DisplayName: "First Manager"),
                TestCancellationToken);

            var second = await bare.CreateUserAsync(
                Hr,
                new ScimUserCreate("lead-b", DisplayName: "Second Manager"),
                TestCancellationToken);

            var denied = await bare.CreateUserAsync(
                Hr,
                new ScimUserCreate("lead-c", DisplayName: "Hidden Manager"),
                TestCancellationToken);

            var foreign = await bare.CreateUserAsync(
                Csv,
                new ScimUserCreate("foreign", DisplayName: "Foreign Manager"),
                TestCancellationToken);

            return new ManagerSequence(first.Id, second.Id, denied.Id, foreign.Id);
        }

        /// <summary>
        /// Creates the employee under the first manager, moves it to the second by reference, renames the second,
        /// reconciles, then replaces it through a source that cannot read the manager, with the hidden, the foreign,
        /// the first and no manager; returns the local account after each of these eight steps.
        /// </summary>
        internal async Task<ManagerStep[]> RunAsync(
            Db db,
            IServiceProvider services
        )
        {
            var store = services.GetRequiredService<EfScimStore<Db>>();
            var type = ScimIdentityResourceTypes.User;
            var source = Hr
                .WithServiceBase(new Uri("https://directory.example/scim/v2/"))
                .WithManagerDisplayAccess((_, _, _) => Task.FromResult(true));

            List<ManagerStep> steps = [];
            var employee = await store.CreateAsync(source, type, Input(First), TestCancellationToken);
            Employee = employee
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The arranged employee has no id.");

            steps.Add(await ReadAsync(db));
            await store.ReplaceAsync(
                source,
                type,
                Employee,
                Input(Second, reference: true),
                null,
                TestCancellationToken);

            steps.Add(await ReadAsync(db));
            await Replace(
                CreateStore(db),
                Hr,
                type,
                Second,
                new JsonObject
                {
                    ["userName"] = "lead-b",
                    ["displayName"] = "Renamed Manager",
                });

            var admin = services.GetRequiredService<ScimAccountAdministration<Db>>();
            await admin.ReconcileAsync(
                source,
                "app",
                Account,
                await TargetRevisionAsync(admin, source, Employee),
                TestCancellationToken);

            steps.Add(await ReadAsync(db));
            var cannotReadTarget = Hr.WithManagerDisplayAccess((_, _, _) => Task.FromResult(false));
            await store.ReplaceAsync(cannotReadTarget, type, Employee, Input(First), null, TestCancellationToken);
            steps.Add(await ReadAsync(db));
            foreach (var manager in new[] { Denied, Foreign, First, null })
            {
                await store.ReplaceAsync(source, type, Employee, Input(manager), null, TestCancellationToken);
                steps.Add(await ReadAsync(db));
            }

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            return steps.ToArray();
        }

        private static async Task<ManagerStep> ReadAsync(
            Db db
        )
        {
            var account = await db
                .Accounts
                .AsNoTracking()
                .SingleAsync(TestCancellationToken);

            return new ManagerStep(account.ProfileName, account.LocalRight);
        }

        private static ScimResourceInput Input(
            string? target,
            bool reference = false
        )
        {
            var type = ScimIdentityResourceTypes.User;
            var body = new Dictionary<string, object>
            {
                ["schemas"] = new[] { type.BaseSchema.Id },
                ["userName"] = "employee",
            };

            if (target is not null)
            {
                body["schemas"] = new[] { type.BaseSchema.Id, ScimAccountProjectionValues.Enterprise };
                Dictionary<string, string> manager = [];
                if (reference)
                {
                    manager["$ref"] = "Users/" + target;
                }
                else
                {
                    manager["value"] = target;
                }

                body.Add(ScimAccountProjectionValues.Enterprise, new { manager });
            }

            return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type);
        }
    }

    private sealed class ManagerGrant : IScimProfileManagerAccess
    {
        private readonly string _denied;

        public ManagerGrant(
            string denied
        )
        {
            _denied = denied;
        }

        internal List<(string Employee, string Manager, ManagerReader Reader)> Calls { get; } = [];

        public Task<bool> CanReadAsync(
            ScimProvisioningScope actor,
            ScimProfileManagerRecipient recipient,
            string sourceId,
            string employeeId,
            ScimResourceTypeDefinition managerType,
            string managerId,
            CancellationToken cancellationToken
        )
        {
            if (recipient.Account != Account)
            {
                throw new InvalidOperationException("The grant was asked for an account the case did not link.");
            }

            var reader = new ManagerReader(
                actor.TenantId,
                actor.ActorId,
                recipient.MappingId,
                sourceId,
                managerType.Name,
                recipient.MappingGeneration,
                recipient.Target,
                recipient.TargetGeneration);

            Calls.Add((employeeId, managerId, reader));

            return Task.FromResult(managerId != _denied);
        }
    }
}
