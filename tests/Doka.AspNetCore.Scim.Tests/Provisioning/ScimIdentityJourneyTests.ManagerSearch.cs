namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly bool[] s_targetInventories = [true, false];

    private static readonly (string Op, string Tag, int Start, int Count, int Total, string Expected)[]
        s_versionFiltersBeforeRename =
        [
            ("eq", "other", 1, 1, 1, "employee-a"),
            ("not-eq", "original", 1, 1, 1, "employee-a"),
            ("eq", "original", 1, 0, 1, ""),
            ("eq", "original", 1, 1, 1, "employee-b"),
            ("ne", "original", 1, 1, 1, "employee-a"),
        ];

    private static readonly (string Op, string Tag, int Start, int Count, int Total, string Expected)[]
        s_versionFiltersAfterRename =
        [
            ("eq", "original", 1, 0, 0, ""),
            ("ne", "original", 2, 1, 2, "employee-b"),
            ("eq", "fresh", 1, 0, 1, ""),
            ("eq", "fresh", 1, 1, 1, "employee-b"),
            ("ne", "fresh", 1, 0, 1, ""),
            ("ne", "fresh", 2, 1, 1, ""),
        ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool> TargetInventories => new(s_targetInventories);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, string, string, int, int, int, string> VersionFiltersBeforeRename => new(
        s_targetInventories.SelectMany(inventory
            => s_versionFiltersBeforeRename.Select(row
                => (inventory, row.Op, row.Tag, row.Start, row.Count, row.Total, row.Expected))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, string, string, int, int, int, string> VersionFiltersAfterRename => new(
        s_targetInventories.SelectMany(inventory
            => s_versionFiltersAfterRename.Select(row
                => (inventory, row.Op, row.Tag, row.Start, row.Count, row.Total, row.Expected))));

    [Theory]
    [MemberData(nameof(VersionFiltersBeforeRename))]
    public async Task GetUsers_VersionFilterOnAnEmployeeWithManagerDisplay_MatchesTheIssuedTag(
        bool hasTargetInventory,
        string op,
        string tag,
        int start,
        int count,
        int total,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartManagerVersionJourneyAsync(hasTargetInventory, cancellationToken);
        var original = await ReadEmployeeTagAsync(journey, "Initial Manager", cancellationToken);
        var value = tag == "other"
            ? journey.OtherTag
            : original;

        // Act
        using var response = await SearchEmployeeVersionsAsync(
            journey.Actor,
            op,
            value,
            start,
            count,
            cancellationToken);

        // Assert
        await AssertEmployeeVersionPageAsync(response, op, value, total, expected, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(TargetInventories))]
    public async Task PatchManager_Rename_IssuesANewTagForTheEmployee(
        bool hasTargetInventory
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartManagerVersionJourneyAsync(hasTargetInventory, cancellationToken);
        var original = await ReadEmployeeTagAsync(journey, "Initial Manager", cancellationToken);

        // Act
        using var renamed = await RenameManagerAsync(journey, cancellationToken);

        // Assert
        Assert.True(renamed.IsSuccessStatusCode);
        Assert.NotEqual(original, await ReadEmployeeTagAsync(journey, "New Manager", cancellationToken));
    }

    [Theory]
    [MemberData(nameof(VersionFiltersAfterRename))]
    public async Task GetUsers_VersionFilterAfterTheManagerRename_MatchesOnlyTheFreshTag(
        bool hasTargetInventory,
        string op,
        string tag,
        int start,
        int count,
        int total,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartManagerVersionJourneyAsync(hasTargetInventory, cancellationToken);
        var original = await ReadEmployeeTagAsync(journey, "Initial Manager", cancellationToken);
        using var renamed = await RenameManagerAsync(journey, cancellationToken);
        var fresh = await ReadEmployeeTagAsync(journey, "New Manager", cancellationToken);
        var value = tag == "fresh"
            ? fresh
            : original;

        // Act
        using var response = await SearchEmployeeVersionsAsync(
            journey.Actor,
            op,
            value,
            start,
            count,
            cancellationToken);

        // Assert
        await AssertEmployeeVersionPageAsync(response, op, value, total, expected, cancellationToken);
    }

    [Fact]
    public async Task GetUser_ManagerHiddenFromTheCaller_IssuesARestrictedTagWithoutDisplay()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartManagerVersionJourneyAsync(false, cancellationToken);
        using var renamed = await RenameManagerAsync(journey, cancellationToken);
        var fresh = await ReadEmployeeTagAsync(journey, "New Manager", cancellationToken);
        App.Services.GetRequiredService<Access>()
            .HiddenManagerId = journey.ManagerId;

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, journey.Path, journey.Actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var document = await ReadAsync(fetched, cancellationToken);
        Assert.False(
            document
                .RootElement
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("manager")
                .TryGetProperty("displayName", out _));

        var restricted = Assert
            .IsType<EntityTagHeaderValue>(fetched.Headers.ETag, exactMatch: false)
            .ToString();

        Assert.Equal(
            restricted,
            document
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.NotEqual(fresh, restricted);
    }

    [Theory]
    [InlineData("eq", "fresh", 1, 0, 0, "")]
    [InlineData("eq", "restricted", 1, 1, 1, "employee-b")]
    [InlineData("ne", "fresh", 2, 1, 2, "employee-b")]
    public async Task GetUsers_VersionFilterWithTheManagerHidden_MatchesOnlyTheRestrictedTag(
        string op,
        string tag,
        int start,
        int count,
        int total,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartManagerVersionJourneyAsync(false, cancellationToken);
        using var renamed = await RenameManagerAsync(journey, cancellationToken);
        var fresh = await ReadEmployeeTagAsync(journey, "New Manager", cancellationToken);
        App.Services.GetRequiredService<Access>()
            .HiddenManagerId = journey.ManagerId;

        var restricted = await ReadEmployeeTagAsync(journey, null, cancellationToken);
        var value = tag == "fresh"
            ? fresh
            : restricted;

        // Act
        using var response = await SearchEmployeeVersionsAsync(
            journey.Actor,
            op,
            value,
            start,
            count,
            cancellationToken);

        // Assert
        await AssertEmployeeVersionPageAsync(response, op, value, total, expected, cancellationToken);
    }

    private async Task<ManagerVersionJourney> StartManagerVersionJourneyAsync(
        bool hasTargetInventory,
        CancellationToken cancellationToken
    )
    {
        var actor = hasTargetInventory
            ? "cache"
            : "cache-no-store";

        if (hasTargetInventory)
        {
            App.Services.GetRequiredService<Access>()
                .AllSearchManagers = new ScimManagerDisplayTargets(null);
        }

        var extension = ScimIdentitySchemas.EnterpriseUser.Id;
        var core = ScimIdentitySchemas.User.Id;
        var (managerId, _) = await CreateResourceAsync(
            "Users",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { core },
                    userName = "supervisor",
                    displayName = "Initial Manager",
                }),
            actor,
            cancellationToken);

        var (otherId, _) = await CreateResourceAsync(
            "Users",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { core },
                    userName = "employee-a",
                }),
            actor,
            cancellationToken);

        using var otherRead = await SendAsync(HttpMethod.Get, "Users/" + otherId, actor, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, otherRead.StatusCode);
        var (employeeId, _) = await CreateResourceAsync(
            "Users",
            JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { core, extension },
                    ["userName"] = "employee-b",
                    [extension] = new { manager = new { value = managerId } },
                }),
            actor,
            cancellationToken);

        return new ManagerVersionJourney(
            actor,
            managerId,
            "Users/" + employeeId,
            Assert
                .IsType<EntityTagHeaderValue>(otherRead.Headers.ETag, exactMatch: false)
                .ToString());
    }

    private Task<HttpResponseMessage> RenameManagerAsync(
        ManagerVersionJourney journey,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        "Users/" + journey.ManagerId,
        journey.Actor,
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"displayName","value":"New Manager"}]}
        """,
        cancellationToken);

    private async Task<string> ReadEmployeeTagAsync(
        ManagerVersionJourney journey,
        string? managerName,
        CancellationToken cancellationToken
    )
    {
        using var fetched = await SendAsync(HttpMethod.Get, journey.Path, journey.Actor, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, fetched.StatusCode);
        using var document = await ReadAsync(fetched, cancellationToken);
        var manager = document
            .RootElement
            .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
            .GetProperty("manager");

        RequireOutcome(
            managerName,
            manager.TryGetProperty("displayName", out var name)
                ? name.GetString()
                : null);

        var tag = fetched.Headers.ETag?.ToString() ?? throw new InvalidOperationException("The employee has no tag.");
        RequireOutcome(
            tag,
            document
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        return tag;
    }

    private Task<HttpResponseMessage> SearchEmployeeVersionsAsync(
        string actor,
        string op,
        string tag,
        int start,
        int count,
        CancellationToken cancellationToken
    )
    {
        var literal = JsonSerializer.Serialize(tag);
        var predicate = op == "not-eq"
            ? "not (meta.version eq " + literal + ")"
            : "meta.version " + op + " " + literal;

        var filter = "userName sw \"employee-\" and " + predicate;
        var target = FormattableString.Invariant(
            $"Users?startIndex={start}&count={count}&sortBy=userName&filter={Uri.EscapeDataString(filter)}");

        return SendAsync(HttpMethod.Get, target, actor, cancellationToken);
    }

    private static async Task AssertEmployeeVersionPageAsync(
        HttpResponseMessage response,
        string op,
        string tag,
        int total,
        string expected,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            total,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var rows = page.RootElement.TryGetProperty("Resources", out var items)
            ? items
                .EnumerateArray()
                .ToArray()
            : [];

        Assert.Equal(
            expected.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            rows.Select(row => row
                .GetProperty("userName")
                .GetString()));

        Assert.All(
            rows,
            row => Assert.Equal(
                op == "eq",
                row
                    .GetProperty("meta")
                    .GetProperty("version")
                    .GetString()
                == tag));
    }

    private sealed record ManagerVersionJourney(
        string Actor,
        string ManagerId,
        string Path,
        string OtherTag
    );
}
