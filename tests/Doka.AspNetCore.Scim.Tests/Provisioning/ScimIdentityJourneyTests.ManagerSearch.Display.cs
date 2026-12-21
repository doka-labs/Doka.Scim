namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string AllManagersActor = "cache";
    private const string LimitedManagersActor = "cache-no-store";

    [Theory]
    [InlineData(AllManagersActor, "{shared}", 1, 0, 3, "")]
    [InlineData(LimitedManagersActor, "{shared}", 1, 0, 1, "")]
    [InlineData(AllManagersActor, "{display} pr", 2, 1, 3, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} pr", 1, 1, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} pr", 2, 1, 1, "")]
    [InlineData(AllManagersActor, "not ({shared})", 1, 10, 1, "staff-d")]
    [InlineData(LimitedManagersActor, "not ({shared})", 1, 10, 3, "staff-a staff-c staff-d")]
    public async Task GetUsers_ManagerDisplayFilter_CountsAndPagesOnlyGrantedTargets(
        string actor,
        string expression,
        int start,
        int count,
        int total,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateManagedStaffAsync(cancellationToken);

        // Act
        using var response = await SearchStaffAsync(actor, expression, start, count, cancellationToken);

        // Assert
        await AssertStaffPageAsync(response, total, expected, cancellationToken);
    }

    [Fact]
    public async Task PatchManager_HiddenManagerRename_Succeeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var hidden = await CreateManagedStaffAsync(cancellationToken);

        // Act
        using var updated = await RenameHiddenManagerAsync(hidden, cancellationToken);

        // Assert
        Assert.True(updated.IsSuccessStatusCode);
    }

    [Theory]
    [InlineData(AllManagersActor, "{changed}", 1, 10, 2, "staff-a staff-c")]
    [InlineData(LimitedManagersActor, "{changed}", 1, 0, 0, "")]
    [InlineData(LimitedManagersActor, "{shared}", 1, 10, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "not ({changed})", 1, 10, 4, "staff-a staff-b staff-c staff-d")]
    [InlineData(LimitedManagersActor, "{display} co \"aReD\"", 1, 10, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} sw \"ShAr\"", 1, 10, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} ew \"D Manager\"", 1, 10, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} gt \"Renamed Manager\"", 1, 10, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} ge \"Shared Manager\"", 1, 10, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} ne \"Renamed Manager\"", 1, 10, 1, "staff-b")]
    [InlineData(LimitedManagersActor, "{display} ne null", 1, 10, 1, "staff-b")]
    [InlineData(AllManagersActor, "{display} lt \"Shared Manager\"", 1, 10, 2, "staff-a staff-c")]
    [InlineData(LimitedManagersActor, "{display} lt \"Shared Manager\"", 1, 0, 0, "")]
    [InlineData(AllManagersActor, "{display} le \"Renamed Manager\"", 1, 10, 2, "staff-a staff-c")]
    [InlineData(LimitedManagersActor, "{display} le \"Renamed Manager\"", 1, 0, 0, "")]
    [InlineData(LimitedManagersActor, "{display} eq null", 1, 10, 3, "staff-a staff-c staff-d")]
    [InlineData(LimitedManagersActor, "{manager} pr", 1, 10, 1, "staff-b")]
    public async Task GetUsers_ManagerDisplayFilterAfterAHiddenRename_MatchesOnlyGrantedDisplays(
        string actor,
        string expression,
        int start,
        int count,
        int total,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var hidden = await CreateManagedStaffAsync(cancellationToken);
        using var updated = await RenameHiddenManagerAsync(hidden, cancellationToken);

        // Act
        using var response = await SearchStaffAsync(actor, expression, start, count, cancellationToken);

        // Assert
        await AssertStaffPageAsync(response, total, expected, cancellationToken);
    }

    [Theory]
    [InlineData("{display} pr", 1, 0, 0, "")]
    [InlineData("not ({display} pr)", 2, 1, 4, "staff-b")]
    public async Task GetUsers_ManagerDisplayFilterWithoutGrantedTargets_TreatsEveryDisplayAsAbsent(
        string expression,
        int start,
        int count,
        int total,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var hidden = await CreateManagedStaffAsync(cancellationToken);
        using var updated = await RenameHiddenManagerAsync(hidden, cancellationToken);
        App.Services.GetRequiredService<Access>()
            .LimitedSearchManagers = new ScimManagerDisplayTargets([]);

        // Act
        using var response = await SearchStaffAsync(LimitedManagersActor, expression, start, count, cancellationToken);

        // Assert
        await AssertStaffPageAsync(response, total, expected, cancellationToken);
    }

    private async Task<string> CreateManagedStaffAsync(
        CancellationToken cancellationToken
    )
    {
        var readable = await CreateStaffMemberAsync("boss-readable", "Shared Manager", null, false, cancellationToken);
        var hidden = await CreateStaffMemberAsync("boss-hidden", "Shared Manager", null, false, cancellationToken);
        await CreateStaffMemberAsync("staff-a", null, hidden, false, cancellationToken);
        await CreateStaffMemberAsync("staff-b", null, readable, true, cancellationToken);
        await CreateStaffMemberAsync("staff-c", null, hidden, false, cancellationToken);
        await CreateStaffMemberAsync("staff-d", null, null, false, cancellationToken);
        var grants = App.Services.GetRequiredService<Access>();
        grants.HiddenManagerId = hidden;
        grants.HideManagerReferences = true;
        grants.AllSearchManagers = new ScimManagerDisplayTargets(null);
        grants.LimitedSearchManagers = new ScimManagerDisplayTargets([readable]);

        return hidden;
    }

    private Task<HttpResponseMessage> RenameHiddenManagerAsync(
        string hidden,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        "Users/" + hidden,
        AllManagersActor,
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"displayName","value":"Renamed Manager"}]}
        """,
        cancellationToken);

    private async Task<string> CreateStaffMemberAsync(
        string login,
        string? display,
        string? managerId,
        bool useReference,
        CancellationToken cancellationToken
    )
    {
        var extension = ScimIdentitySchemas.EnterpriseUser.Id;
        var fields = new Dictionary<string, object>
        {
            ["schemas"] = managerId is null
                ? new[] { ScimIdentitySchemas.User.Id }
                : new[] { ScimIdentitySchemas.User.Id, extension },
            ["userName"] = login,
        };

        if (display is not null)
        {
            fields["displayName"] = display;
        }

        if (managerId is not null)
        {
            var manager = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [useReference
                    ? "$ref"
                    : "value"] = useReference
                    ? "Users/" + managerId
                    : managerId,
            };

            fields[extension] = new { manager };
        }

        var (id, _) = await CreateResourceAsync(
            "Users",
            JsonSerializer.Serialize(fields),
            AllManagersActor,
            cancellationToken);

        return id;
    }

    private Task<HttpResponseMessage> SearchStaffAsync(
        string actor,
        string expression,
        int start,
        int count,
        CancellationToken cancellationToken
    )
    {
        var display = ScimIdentitySchemas.EnterpriseUser.Id + ":manager.displayName";
        var resolved = expression
            .Replace("{shared}", "{display} eq \"sHaReD mAnAgEr\"", StringComparison.Ordinal)
            .Replace("{changed}", "{display} eq \"Renamed Manager\"", StringComparison.Ordinal)
            .Replace("{display}", display, StringComparison.Ordinal)
            .Replace("{manager}", ScimIdentitySchemas.EnterpriseUser.Id + ":manager", StringComparison.Ordinal);

        var filter = "userName sw \"staff-\" and (" + resolved + ")";
        var path = FormattableString.Invariant(
            $"Users?startIndex={start}&count={count}&sortBy=userName&filter={Uri.EscapeDataString(filter)}");

        return SendAsync(HttpMethod.Get, path, actor, cancellationToken);
    }

    private static async Task AssertStaffPageAsync(
        HttpResponseMessage response,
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

        var actual = page.RootElement.TryGetProperty("Resources", out var rows)
            ? rows
                .EnumerateArray()
                .Select(row => row
                    .GetProperty("userName")
                    .GetString())
                .ToArray()
            : [];

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), actual);
    }
}
