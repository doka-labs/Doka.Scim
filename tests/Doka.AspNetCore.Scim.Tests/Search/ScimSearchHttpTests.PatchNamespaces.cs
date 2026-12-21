using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on PATCH assignments, comparisons and journal entries inside the namespace of each extension.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const string Staff = "urn:example:staff";
    private const string Payroll = "urn:example:staff:payroll";
    private const string OriginalUserName = "Stra\u00dfe";

    [Fact]
    public async Task Patch_AddingAnEqualExtensionUserNameUnderItsComparison_KeepsTheValueVersionAndJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartReusedUserNameAsync(cancellationToken);
        var user = await host.CreateBoundUserNameAsync(cancellationToken);

        // Act
        using var repeated = await host.AddUserNameAsync(user.Id, BadgeSchema + ":userName", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        var retained = await host.PageAsync("Users/" + user.Id, "all", cancellationToken);
        Assert.Equal(OriginalUserName, (string?)retained[BadgeSchema]?["userName"]);
        Assert.Equal(user.Version, (string?)retained["meta"]?["version"]);
        Assert.Single(await host.ReadChangedAttributesAsync(user.Id, cancellationToken));
    }

    [Fact]
    public async Task Patch_AddingADifferentBaseUserName_ChangesOnlyItWithANewVersionAndJournalEntry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartReusedUserNameAsync(cancellationToken);
        var user = await host.CreateBoundUserNameAsync(cancellationToken);
        using var repeated = await host.AddUserNameAsync(user.Id, BadgeSchema + ":userName", cancellationToken);

        // Act
        using var changed = await host.AddUserNameAsync(user.Id, "userName", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var updated = await host.PageAsync("Users/" + user.Id, "all", cancellationToken);
        Assert.Equal("STRASSE", (string?)updated["userName"]);
        Assert.Equal(OriginalUserName, (string?)updated[BadgeSchema]?["userName"]);
        Assert.NotEqual(user.Version, (string?)updated["meta"]?["version"]);
        var history = await host.ReadChangedAttributesAsync(user.Id, cancellationToken);
        Assert.Equal(2, history.Length);
        Assert.Equal("userName", history[1]);
    }

    [Fact]
    public async Task Patch_AssignmentSpellingAnExtensionInsideAnotherExtension_IsRejectedAsInvalidPath()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffAndPayrollAsync(cancellationToken);
        var id = await host.CreateStaffSubjectAsync(cancellationToken);

        // Act
        using var rejected = await host.SendAsync(
            "Users/" + id,
            "all",
            StaffPatch(new JsonObject { [Staff] = new JsonObject { ["payroll:label"] = "payroll-after" } }),
            HttpMethod.Patch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal("invalidPath", (string?)(await BodyAsync(rejected, cancellationToken))["scimType"]);
    }

    [Fact]
    public async Task Patch_RejectedCrossExtensionAssignment_LeavesTheResourceAndTheJournalUnchanged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffAndPayrollAsync(cancellationToken);
        var id = await host.CreateStaffSubjectAsync(cancellationToken);
        var baseline = await host.PageAsync("Users/" + id, "all", cancellationToken);
        var initialHistory = await host.ReadChangedAttributesAsync(id, cancellationToken);

        // Act
        using var rejected = await host.SendAsync(
            "Users/" + id,
            "all",
            StaffPatch(new JsonObject { [Staff] = new JsonObject { ["payroll:label"] = "payroll-after" } }),
            HttpMethod.Patch,
            cancellationToken);

        // Assert
        Assert.Single(initialHistory);
        Assert.True(JsonNode.DeepEquals(baseline, await host.PageAsync("Users/" + id, "all", cancellationToken)));
        Assert.Equal(initialHistory, await host.ReadChangedAttributesAsync(id, cancellationToken));
    }

    [Fact]
    public async Task Patch_AssignmentsInTheirOwnExtensions_UpdatesBothWithANewVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffAndPayrollAsync(cancellationToken);
        var id = await host.CreateStaffSubjectAsync(cancellationToken);
        var baseline = await host.PageAsync("Users/" + id, "all", cancellationToken);
        await host.RejectCrossExtensionAssignmentAsync(id, cancellationToken);

        // Act
        using var accepted = await host.SendAsync(
            "Users/" + id,
            "all",
            StaffPatch(new JsonObject { [Payroll] = new JsonObject { ["label"] = "payroll-after" } }),
            HttpMethod.Patch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var updated = await host.PageAsync("Users/" + id, "all", cancellationToken);
        Assert.Equal("staff-after", (string?)updated[Staff]?["label"]);
        Assert.Equal("payroll-after", (string?)updated[Payroll]?["label"]);
        Assert.NotEqual((string?)baseline["meta"]?["version"], (string?)updated["meta"]?["version"]);
    }

    [Fact]
    public async Task Patch_AssignmentsInTheirOwnExtensions_JournalsBothChangedPaths()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffAndPayrollAsync(cancellationToken);
        var id = await host.CreateStaffSubjectAsync(cancellationToken);
        await host.RejectCrossExtensionAssignmentAsync(id, cancellationToken);

        // Act
        using var accepted = await host.SendAsync(
            "Users/" + id,
            "all",
            StaffPatch(new JsonObject { [Payroll] = new JsonObject { ["label"] = "payroll-after" } }),
            HttpMethod.Patch,
            cancellationToken);

        // Assert
        var history = await host.ReadChangedAttributesAsync(id, cancellationToken);
        Assert.Equal(2, history.Length);
        Assert.Equal(
            new[] { Staff + ":label", Payroll + ":label" },
            history[1]
                .Split(' ')
                .Order(StringComparer.Ordinal));
    }

    /// <summary>Replaces the staff label and adds the given extension assignment in one patch.</summary>
    private static JsonObject StaffPatch(
        JsonObject assignment
    ) => new()
    {
        ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
        ["Operations"] = new JsonArray(
            new JsonObject
            {
                ["op"] = "replace",
                ["path"] = Staff + ":label",
                ["value"] = "staff-after",
            },
            new JsonObject
            {
                ["op"] = "add",
                ["value"] = assignment,
            }),
    };

    /// <summary>Starts a host whose user type reuses the user name descriptor in the badge extension.</summary>
    private static async Task<ScimSearchHttpTests> StartReusedUserNameAsync(
        CancellationToken cancellationToken
    )
    {
        if (!ScimIdentitySchemas.User.TryGetAttribute("userName", out var userName))
        {
            throw new InvalidOperationException("The user schema has no user name.");
        }

        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes =
                [
                    new ScimResourceTypeDefinition(
                        "User",
                        "/Users",
                        ScimIdentitySchemas.User,
                        [new ScimSchemaExtension(new ScimSchemaDefinition(BadgeSchema, "Badge", [userName]), false)]),
                ],
            },
            cancellationToken);

        return host;
    }

    /// <summary>Starts a host whose user type has the staff extension and the payroll extension below it.</summary>
    private static async Task<ScimSearchHttpTests> StartStaffAndPayrollAsync(
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes =
                [
                    new ScimResourceTypeDefinition(
                        "User",
                        "/Users",
                        ScimIdentitySchemas.User,
                        [
                            new ScimSchemaExtension(
                                new ScimSchemaDefinition(
                                    Staff,
                                    "Staff",
                                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                                false),
                            new ScimSchemaExtension(
                                new ScimSchemaDefinition(
                                    Payroll,
                                    "Payroll",
                                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                                false),
                        ]),
                ],
            },
            cancellationToken);

        return host;
    }

    /// <summary>Creates a user whose base and badge user names are both Strasse with a sharp s.</summary>
    private async Task<BoundUserName> CreateBoundUserNameAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            "Users",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, BadgeSchema),
                ["userName"] = OriginalUserName,
                [BadgeSchema] = new JsonObject { ["userName"] = OriginalUserName },
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();
        var baseline = await BodyAsync(created, cancellationToken);

        return new BoundUserName(
            (string?)baseline["id"] ?? throw new InvalidOperationException("The user has no id."),
            (string?)baseline["meta"]?["version"]);
    }

    private Task<HttpResponseMessage> AddUserNameAsync(
        string id,
        string field,
        CancellationToken cancellationToken
    ) => SendAsync(
        "Users/" + id,
        "all",
        new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
            ["Operations"] = new JsonArray(
                new JsonObject
                {
                    ["op"] = "add",
                    ["path"] = field,
                    ["value"] = "STRASSE",
                }),
        },
        HttpMethod.Patch,
        cancellationToken);

    private async Task<string> CreateStaffSubjectAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            "Users",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, Staff, Payroll),
                ["userName"] = "subject",
                [Staff] = new JsonObject { ["label"] = "staff-before" },
                [Payroll] = new JsonObject { ["label"] = "payroll-before" },
            },
            cancellationToken);

        created.EnsureSuccessStatusCode();

        return (string?)(await BodyAsync(created, cancellationToken))["id"]
            ?? throw new InvalidOperationException("The user has no id.");
    }

    private async Task RejectCrossExtensionAssignmentAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        using var rejected = await SendAsync(
            "Users/" + id,
            "all",
            StaffPatch(new JsonObject { [Staff] = new JsonObject { ["payroll:label"] = "payroll-after" } }),
            HttpMethod.Patch,
            cancellationToken);
    }

    private async Task<string[]> ReadChangedAttributesAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .Where(row => row.ResourceId == id)
            .OrderBy(row => row.Revision)
            .Select(row => row.ChangedAttributes)
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>A user with the bound user name and the version it was created with.</summary>
    private sealed record BoundUserName(
        string Id,
        string? Version
    );
}
