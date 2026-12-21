using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_GroupRulesBeyondTheFirstKeyBatch_FindsEveryRuleOfTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var group = (await CreateStore(db)
            .CreateGroupAsync(Hr, new ScimGroupCreate("staff"), TestCancellationToken)).Id;

        var host = new Host { Automatic = true };
        var first = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, "hr", []) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        var store = CreateStore(db, first);
        var member =
            (await store.CreateUserAsync(Hr, new ScimUserCreate("person", Active: true), TestCancellationToken)).Id;

        await SetMembers(store, Hr, group, "staff", member);
        var rules = Enumerable
            .Range(0, 128)
            .Select(i => new ScimGroupRight("hr", FormattableString.Invariant($"unbound-{i}"), "other", "unused"))
            .Append(new ScimGroupRight("hr", group, "read", "reader"))
            .Append(new ScimGroupRight("hr", group, "write", "writer"))
            .Append(new ScimGroupRight("csv", group, "csv", "csv-only", Tenant: "partner"));

        var next = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 2, "hr", rules) { LinkedTenants = ["partner"] },
            host,
            TimeProvider.System);

        var admin = new ScimAccountAdministration<Db>(CreateStore(db, next), [next]);

        // Act
        var preview = await admin.PreviewAsync(Hr, "app", Account, TestCancellationToken);

        // Assert
        Assert.Equal(["reader", "writer"], preview.AddedRights);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RootGroupNestingBothGroupsOfTheUser_GrantsTheInheritedRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var paths = await ArrangeTwoGroupPathsAsync(db);

        // Act
        await NestBothPathsAsync(paths);

        // Assert
        Assert.Equal(["reader"], await ProviderRights(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_OneOfTwoGroupPaths_KeepsTheInheritedRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var paths = await ArrangeTwoGroupPathsAsync(db);
        await NestBothPathsAsync(paths);

        // Act
        await paths.Store.DeleteAsync(Hr, ScimIdentityResourceTypes.Group, paths.Left, null, TestCancellationToken);

        // Assert
        Assert.Equal(["reader"], await ProviderRights(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_LastGroupPath_RemovesTheInheritedRightAndKeepsTheLocalRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var paths = await ArrangeTwoGroupPathsAsync(db);
        await NestBothPathsAsync(paths);
        await paths.Store.DeleteAsync(Hr, ScimIdentityResourceTypes.Group, paths.Left, null, TestCancellationToken);

        // Act
        await paths.Store.DeleteAsync(Hr, ScimIdentityResourceTypes.Group, paths.Right, null, TestCancellationToken);

        // Assert
        Assert.Empty(await ProviderRights(db));
        Assert.True(await LocalRightAsync(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task SetMembers_UnmappedGroup_LeavesTheSharedAccountRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var contributions = await ArrangeMappedContributionsAsync(db);
        var revision = await MaxTargetRevisionAsync(db);

        // Act
        var updated = await SetMembers(
            contributions.Store,
            Hr,
            contributions.Unrelated,
            "unmapped",
            contributions.HrUser);

        // Assert
        Assert.Equal(
            contributions.HrUser,
            updated
                .Resource
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());

        Assert.Equal(revision, await MaxTargetRevisionAsync(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MappedGroupOfOneSourceCleared_AdvancesTheAccountAndKeepsTheOtherSourcesRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var contributions = await ArrangeMappedContributionsAsync(db);
        await SetMembers(contributions.Store, Hr, contributions.Unrelated, "unmapped", contributions.HrUser);
        var revision = await MaxTargetRevisionAsync(db);

        // Act
        await ClearGroupAsync(contributions.Store, Hr, contributions.HrGroup, "hr-readers");

        // Assert
        Assert.Equal(revision + 1, await MaxTargetRevisionAsync(db));
        Assert.Equal(["reader"], await ProviderRights(db));
        var origin = Assert.Single(
            await db
                .Set<ScimAccountRight>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));

        Assert.Equal(contributions.CsvGroup, origin.GroupId);
        Assert.Equal("csv-map", origin.MappingId);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_MappedGroupsOfBothSourcesCleared_RemovesTheRightAndKeepsTheLocalRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var contributions = await ArrangeMappedContributionsAsync(db);
        await ClearGroupAsync(contributions.Store, Hr, contributions.HrGroup, "hr-readers");

        // Act
        await ClearGroupAsync(contributions.Store, Csv, contributions.CsvGroup, "csv-readers");

        // Assert
        Assert.Empty(await ProviderRights(db));
        Assert.True(await LocalRightAsync(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_EmployeeAddedToANestedTeam_GrantsTheDirectAndTheAncestorRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var team = await ArrangeEmployeeTeamAsync(db);

        // Act
        await team.SetTeamAsync(team.Employee);

        // Assert
        Assert.Equal(["manager", "reader"], await ProviderRights(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_EmployeeRemovedFromTheTeam_RemovesBothRightsAndKeepsTheLocalRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var team = await ArrangeEmployeeTeamAsync(db);
        await team.SetTeamAsync(team.Employee);

        // Act
        await team.SetTeamAsync(null);

        // Assert
        Assert.Empty(await ProviderRights(db));
        Assert.True(await LocalRightAsync(db));
    }

    [Theory]
    [DatabaseLines(4, 1)]
    [DatabaseLines(129, 2)]
    public async Task ReplaceAsync_UnmappedGroupChange_ReadsLinksAndContributionsOncePerBatch(
        int databaseLevel,
        int efLevel,
        int memberCount,
        int expectedReads
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = Create(database, connection, observer);
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy("tenant", "app", 1, null, []) { LinkedTenants = ["partner"] },
            new Host
            {
                Automatic = true,
                AccountPerUser = true,
            },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var group = (await store.CreateGroupAsync(Hr, new ScimGroupCreate("staff"), TestCancellationToken)).Id;
        var members = new JsonArray();
        for (var i = 0; i < memberCount; i++)
        {
            var user = await store.CreateUserAsync(
                Hr,
                new ScimUserCreate(FormattableString.Invariant($"member-{i}")),
                TestCancellationToken);

            members.Add(new JsonObject { ["value"] = user.Id });
        }

        db.ChangeTracker.Clear();
        observer.Reads.Clear();

        // Act
        await Replace(
            store,
            Hr,
            ScimIdentityResourceTypes.Group,
            group,
            new JsonObject
            {
                ["displayName"] = "staff",
                ["members"] = members,
            });

        // Assert
        var links = "FROM " + database.QuoteIdentifier("Ac_ScimAccountLinks");
        var rights = "FROM " + database.QuoteIdentifier("Ac_ScimAccountRights");
        Assert.Equal(expectedReads, observer.Reads.Count(sql => sql.Contains(links, StringComparison.Ordinal)));
        Assert.Equal(expectedReads, observer.Reads.Count(sql => sql.Contains(rights, StringComparison.Ordinal)));
        Assert.Empty(await ProviderRights(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_SourceWithoutGroupMappings_ReadsNoAffiliations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var observer = new ScimQueryObserver();
        await using var db = Create(database, connection, observer);
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                "hr",
                [new ScimGroupRight("csv", "csv-group", "role", "reader", Tenant: "partner")])
            {
                LinkedTenants = ["partner"],
            },
            new Host { Automatic = true },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        await store.CreateUserAsync(Hr, new ScimUserCreate("member", Active: true), TestCancellationToken);
        var admin = new ScimAccountAdministration<Db>(store, [mapping]);
        observer.Reads.Clear();

        // Act
        var preview = await admin.PreviewAsync(Hr, "app", Account, TestCancellationToken);

        // Assert
        Assert.Empty(preview.AddedRights);
        Assert.DoesNotContain(observer.Reads, sql => sql.Contains("ScimGroupAffiliations", StringComparison.Ordinal));
    }

    private static async Task<bool> LocalRightAsync(
        Db db
    ) => (await db
        .Accounts
        .AsNoTracking()
        .SingleAsync(TestCancellationToken)).LocalRight;

    private static Task<long> MaxTargetRevisionAsync(
        Db db
    ) => db
        .Set<ScimAccountEvent>()
        .AsNoTracking()
        .MaxAsync(row => row.TargetRevision, TestCancellationToken);

    private static Task<ScimResourceSnapshot> ClearGroupAsync(
        EfScimStore<Db> store,
        ScimProvisioningScope scope,
        string group,
        string name
    ) => Replace(store, scope, ScimIdentityResourceTypes.Group, group, new JsonObject { ["displayName"] = name });

    private static async Task<TwoGroupPaths> ArrangeTwoGroupPathsAsync(
        Db db
    )
    {
        var bare = CreateStore(db);
        var left = (await bare.CreateGroupAsync(Hr, new ScimGroupCreate("left"), TestCancellationToken)).Id;
        var right = (await bare.CreateGroupAsync(Hr, new ScimGroupCreate("right"), TestCancellationToken)).Id;
        var root = (await bare.CreateGroupAsync(Hr, new ScimGroupCreate("root"), TestCancellationToken)).Id;
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                "hr",
                [new ScimGroupRight("hr", root, "root-role", "reader", true)]) { LinkedTenants = ["partner"] },
            new Host { Automatic = true },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var user = (await store.CreateUserAsync(Hr, new ScimUserCreate("member", Active: true), TestCancellationToken))
            .Id;

        await SetMembers(store, Hr, left, "left", user);
        await SetMembers(store, Hr, right, "right", user);

        return new TwoGroupPaths(store, left, right, root);
    }

    private static Task<ScimResourceSnapshot> NestBothPathsAsync(
        TwoGroupPaths paths
    ) => Replace(
        paths.Store,
        Hr,
        ScimIdentityResourceTypes.Group,
        paths.Root,
        new JsonObject
        {
            ["displayName"] = "root",
            ["members"] = new JsonArray(
                new JsonObject { ["value"] = paths.Left },
                new JsonObject { ["value"] = paths.Right }),
        });

    private static async Task<MappedContributions> ArrangeMappedContributionsAsync(
        Db db
    )
    {
        var bare = CreateStore(db);
        var hrGroup = (await bare.CreateGroupAsync(Hr, new ScimGroupCreate("hr-readers"), TestCancellationToken)).Id;
        var csvGroup = (await bare.CreateGroupAsync(Csv, new ScimGroupCreate("csv-readers"), TestCancellationToken)).Id;
        var unrelated = (await bare.CreateGroupAsync(Hr, new ScimGroupCreate("unmapped"), TestCancellationToken)).Id;
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                "hr",
                [
                    new ScimGroupRight("hr", hrGroup, "hr-map", "reader"),
                    new ScimGroupRight("csv", csvGroup, "csv-map", "reader", Tenant: "partner"),
                ]) { LinkedTenants = ["partner"] },
            new Host { Automatic = true },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var hr = (await store.CreateUserAsync(
            Hr,
            new ScimUserCreate("person", Active: true),
            TestCancellationToken)).Id;

        var csv = (await store.CreateUserAsync(Csv, new ScimUserCreate("person", Active: true), TestCancellationToken))
            .Id;

        await SetMembers(store, Hr, hrGroup, "hr-readers", hr);
        await SetMembers(store, Csv, csvGroup, "csv-readers", csv);

        return new MappedContributions(store, hrGroup, csvGroup, unrelated, hr);
    }

    private static async Task<EmployeeTeam> ArrangeEmployeeTeamAsync(
        Db db
    )
    {
        var employee = new ScimResourceTypeDefinition("Employee", "/Employees", ScimIdentitySchemas.User);
        var groupSchema = ScimIdentitySchemas.Group;
        var attributes = groupSchema.Attributes.Select(field => field.Name != "members"
            ? field
            : new ScimAttributeDefinition(
                field.Name,
                field.Type,
                multiValued: true,
                subAttributes: field.SubAttributes.Select(child => child.Name == "$ref"
                    ? new ScimAttributeDefinition(
                        child.Name,
                        child.Type,
                        caseExact: child.CaseExact,
                        mutability: child.Mutability,
                        referenceTypes: ["Employee", "Group"])
                    : child)));

        var group = new ScimResourceTypeDefinition(
            "Group",
            "/Groups",
            new ScimSchemaDefinition(groupSchema.Id, groupSchema.Name, attributes));

        var scope = new ScimProvisioningScope("tenant", "hr", "admin", referenceTypes: [employee, group]);
        var bare = CreateStore(db);
        var team = (await bare.CreateGroupAsync(scope, new ScimGroupCreate("team"), TestCancellationToken)).Id;
        var parent = (await bare.CreateGroupAsync(scope, new ScimGroupCreate("parent"), TestCancellationToken)).Id;
        var mapping = new ScimAccountMapping<Db>(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                "hr",
                [
                    new ScimGroupRight("hr", team, "team-role", "reader"),
                    new ScimGroupRight("hr", parent, "parent-role", "manager", true),
                ]) { LinkedTenants = ["partner"] },
            new Host { Automatic = true },
            TimeProvider.System);

        var store = CreateStore(db, mapping);
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { employee.BaseSchema.Id },
                    userName = "custom-account",
                    active = true,
                }),
            employee);

        var id = (await store.CreateAsync(scope, employee, input, TestCancellationToken))
            .Resource
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The arranged employee has no id.");

        var arranged = new EmployeeTeam(store, scope, group, team, id);
        await arranged.SetMembersAsync(parent, "parent", team);

        return arranged;
    }

    /// <summary>A user directly in two groups, left and right, and a root group whose right is inherited.</summary>
    private sealed record TwoGroupPaths(
        EfScimStore<Db> Store,
        string Left,
        string Right,
        string Root
    );

    /// <summary>Users of two sources in their mapped groups, beside an unmapped group of the HR source.</summary>
    private sealed record MappedContributions(
        EfScimStore<Db> Store,
        string HrGroup,
        string CsvGroup,
        string Unrelated,
        string HrUser
    );

    /// <summary>A custom employee type, a team inside a parent group and the store that maps both groups.</summary>
    private sealed class EmployeeTeam
    {
        private readonly ScimResourceTypeDefinition _group;
        private readonly ScimProvisioningScope _scope;
        private readonly EfScimStore<Db> _store;
        private readonly string _team;

        internal EmployeeTeam(
            EfScimStore<Db> store,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition group,
            string team,
            string employee
        )
        {
            _store = store;
            _scope = scope;
            _group = group;
            _team = team;
            Employee = employee;
        }

        internal string Employee { get; }

        internal Task<ScimResourceSnapshot> SetTeamAsync(
            string? child
        ) => SetMembersAsync(_team, "team", child);

        internal Task<ScimResourceSnapshot> SetMembersAsync(
            string owner,
            string name,
            string? child
        )
        {
            var members = new JsonArray();
            if (child is not null)
            {
                members.Add(new JsonObject { ["value"] = child });
            }

            return Replace(
                _store,
                _scope,
                _group,
                owner,
                new JsonObject
                {
                    ["displayName"] = name,
                    ["members"] = members,
                });
        }
    }
}
