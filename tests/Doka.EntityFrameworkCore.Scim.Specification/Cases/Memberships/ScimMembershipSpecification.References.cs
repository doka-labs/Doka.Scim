using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines("v2", "https://scim.example/other/v2/Staff%3APeople/")]
    [DatabaseLines("v2", "https://scim.example/payroll/v2/Staff:People/")]
    [DatabaseLines("v12", "https://scim.example/other/v2/Staff%3APeople/")]
    [DatabaseLines("v12", "https://scim.example/payroll/v12/Staff:People/")]
    public async Task PatchAsync_MemberReferenceOfAnotherMountOrEscape_ReturnsInvalidValueWithoutAChange(
        int databaseLevel,
        int efLevel,
        string mount,
        string collection
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var payroll = await ArrangePayrollAsync(CreateStore(db), mount);
        var journals = await db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => PatchMemberReferenceAsync(
            CreateStore(db),
            payroll,
            collection + payroll.UserId));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Equal(
            journals,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));

        Assert.False(
            await db
                .Set<ScimGroupMemberRecord>()
                .AnyAsync(TestCancellationToken));

        var prior = await CreateStore(db)
            .GetAsync(payroll.PayrollScope, ScimMembershipValues.Group, payroll.GroupId, TestCancellationToken);

        Assert.NotNull(prior);
        Assert.Equal(
            "team",
            prior
                .Resource
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines("v2")]
    [DatabaseLines("v12")]
    public async Task PatchAsync_RelativeMemberReferenceWithEquivalentEscapes_LinksTheUserDirectly(
        int databaseLevel,
        int efLevel,
        string mount
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var payroll = await ArrangePayrollAsync(store, mount);
        var reference = "Staff%3APeople/" + payroll.UserId;

        // Act
        var updated = await PatchMemberReferenceAsync(store, payroll, reference);

        // Assert
        Assert.Equal(
            reference,
            Assert
                .Single(
                    updated
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("$ref")
                .GetString());

        var member = await store.GetAsync(
            payroll.PayrollScope,
            ScimMembershipValues.EscapedStaff,
            payroll.UserId,
            TestCancellationToken);

        Assert.NotNull(member);
        Assert.Equal("direct", Groups(member)[payroll.GroupId]);
        Assert.Equal(
            "https://scim.example/payroll/" + mount + "/Groups/" + payroll.GroupId,
            Assert
                .Single(
                    member
                        .Resource
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [DatabaseLines("v2")]
    [DatabaseLines("v12")]
    public async Task CreateAsync_GroupNestingTheMembersGroupLink_MakesTheUserAnIndirectMember(
        int databaseLevel,
        int efLevel,
        string mount
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var payroll = await ArrangePayrollAsync(store, mount);
        await PatchMemberReferenceAsync(store, payroll, "Staff%3APeople/" + payroll.UserId);
        var member =
            await store.GetAsync(
                payroll.PayrollScope,
                ScimMembershipValues.EscapedStaff,
                payroll.UserId,
                TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        var link = member
            .Resource
            .GetProperty("groups")[0]
            .GetProperty("$ref")
            .GetString();

        var outer = Body("outer");
        outer["members"] = new JsonArray(new JsonObject { ["$ref"] = link });

        // Act
        var outerId = await CreateAsync(store, ScimMembershipValues.Group, outer, payroll.PayrollScope);

        // Assert
        var nested = await store.GetAsync(
            payroll.PayrollScope,
            ScimMembershipValues.EscapedStaff,
            payroll.UserId,
            TestCancellationToken);

        Assert.NotNull(nested);
        Assert.Equal("indirect", Groups(nested)[outerId]);
    }

    [Theory]
    [DatabaseLines("foreign-value")]
    [DatabaseLines("device-type")]
    [DatabaseLines("other-host")]
    [DatabaseLines("other-base")]
    [DatabaseLines("foreign-value-beside-reference")]
    public async Task ReplaceAsync_MemberOutsideTheScopeOrOfTheWrongType_Returns400(
        int databaseLevel,
        int efLevel,
        string member
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var edge = await ArrangeReferencedEdgeAsync(store);
        var invalid = Body("group");
        invalid["members"] = new JsonArray(InvalidMember(member, edge));

        // Act
        var error = await Record.ExceptionAsync(() => ReplaceAsync(store, edge.GroupId, invalid));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_GroupAfterItsMemberWasRenamed_KeepsTheImmutableEdgeDisplayAndReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var edge = await ArrangeReferencedEdgeAsync(CreateStore(db));
        await using var reload = Context(database, connection);

        // Act
        var snapshot = await CreateStore(reload)
            .GetAsync(Scope, ScimMembershipValues.Group, edge.GroupId, TestCancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        var member = Assert.Single(
            snapshot
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            "edge",
            member
                .GetProperty("display")
                .GetString());

        Assert.Equal(
            edge.Reference,
            member
                .GetProperty("$ref")
                .GetString());

        Assert.False(member.TryGetProperty("value", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ImmutableEdgeDisplayChanged_ReturnsMutability(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var edge = await ArrangeReferencedEdgeAsync(CreateStore(db));
        await using var reload = Context(database, connection);
        var changed = (JsonObject)edge.GroupBody.DeepClone();
        Assert
            .IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(changed["members"], exactMatch: false)[0],
                exactMatch: false)["display"] = "modified";

        // Act
        var error = await Record.ExceptionAsync(() => ReplaceAsync(CreateStore(reload), edge.GroupId, changed));

        // Assert
        Assert.Equal(
            "mutability",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    private static async Task<PayrollMembers> ArrangePayrollAsync(
        EfScimStore<DbContext> store,
        string mount
    )
    {
        var scope = new ScimProvisioningScope(
            "tenant",
            "payroll",
            "actor",
            serviceBase: new Uri("https://scim.example/payroll/" + mount + "/"),
            referenceTypes: [ScimMembershipValues.EscapedStaff, ScimMembershipValues.Group]);

        var user = await CreateAsync(
            store,
            ScimMembershipValues.EscapedStaff,
            new JsonObject { ["userName"] = "subject" },
            scope);

        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("team"), scope);

        return new PayrollMembers(scope, user, group);
    }

    /// <summary>Renames the group and adds one member by reference in the same patch.</summary>
    private static Task<ScimResourceSnapshot> PatchMemberReferenceAsync(
        EfScimStore<DbContext> store,
        PayrollMembers payroll,
        string reference
    )
    {
        var body = $$"""
            {"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[
            {"op":"replace","path":"displayName","value":"renamed"},
            {"op":"add","path":"members","value":[{"$ref":"{{reference}}"}]}]}
            """;

        return store.PatchAsync(
            payroll.PayrollScope,
            ScimMembershipValues.Group,
            payroll.GroupId,
            ScimPatchParser.Parse(Encoding.UTF8.GetBytes(body), ScimMembershipValues.Group),
            null,
            TestCancellationToken);
    }

    /// <summary>Creates a group whose edge references a user by URL, then renames that user.</summary>
    private static async Task<ReferencedEdge> ArrangeReferencedEdgeAsync(
        EfScimStore<DbContext> store
    )
    {
        var user = await CreateAsync(
            store,
            ScimMembershipValues.User,
            new JsonObject
            {
                ["userName"] = "subject",
                ["displayName"] = "Before",
            });

        var foreign = await CreateAsync(
            store,
            ScimMembershipValues.User,
            new JsonObject { ["userName"] = "subject" },
            new ScimProvisioningScope("tenant", "other", "actor"));

        var reference = new Uri(
            Scope.ServiceBase ?? throw new InvalidOperationException("The arranged scope has no service base."),
            "Users/" + user).AbsoluteUri;

        var body = Body("group");
        body["members"] = new JsonArray(
            new JsonObject
            {
                ["$ref"] = reference,
                ["display"] = "edge",
                ["type"] = "User",
            });

        var group = await CreateAsync(store, ScimMembershipValues.Group, body);
        await store.ReplaceAsync(
            Scope,
            ScimMembershipValues.User,
            user,
            Bind(
                ScimMembershipValues.User,
                new JsonObject
                {
                    ["userName"] = "subject",
                    ["displayName"] = "After",
                }),
            null,
            TestCancellationToken);

        return new ReferencedEdge(user, foreign, reference, group, body);
    }

    /// <summary>
    /// Builds the member of a data row: a foreign id, a wrong type, a foreign host or base, or a mix.
    /// </summary>
    private static JsonObject InvalidMember(
        string kind,
        ReferencedEdge edge
    ) => kind switch
    {
        "foreign-value" => new JsonObject { ["value"] = edge.Foreign },
        "device-type" => new JsonObject
        {
            ["value"] = edge.UserId,
            ["type"] = "Device",
        },
        "other-host" => new JsonObject { ["$ref"] = "https://other.example/scim/v2/Users/" + edge.UserId },
        "other-base" => new JsonObject { ["$ref"] = "https://scim.example/other/Users/" + edge.UserId },
        _ => new JsonObject
        {
            ["value"] = edge.Foreign,
            ["$ref"] = edge.Reference,
        },
    };

    /// <summary>A user under an escaped collection path and an empty group, both in the payroll source.</summary>
    private sealed record PayrollMembers(
        ScimProvisioningScope PayrollScope,
        string UserId,
        string GroupId
    );

    /// <summary>
    /// A group whose only edge references a renamed user, the foreign twin of that user and the body.
    /// </summary>
    private sealed record ReferencedEdge(
        string UserId,
        string Foreign,
        string Reference,
        string GroupId,
        JsonObject GroupBody
    );
}
