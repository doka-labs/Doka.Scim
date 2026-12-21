namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string VersionWriter = "cache";

    private static readonly (string Login, bool Managed)[] s_versionPeople =
    [
        ("person-a", true),
        ("person-b", false),
        ("person-c", true),
    ];

    private static readonly (string Op, string Boundary)[] s_versionComparisons =
    [
        ("ge", "anchor"),
        ("gt", "anchor"),
        ("le", "anchor"),
        ("lt", "anchor"),
        ("ge", "accent"),
        ("lt", "accent"),
        ("le", "upper"),
        ("gt", "upper"),
    ];

    private static readonly bool[] s_displayVisibilities = [true, false];
    private static readonly string[] s_versionFragments = ["sw", "co", "ew"];
    private static readonly string[] s_sortDirections = ["ascending", "descending"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, string> VersionPeople => new(
        s_displayVisibilities.SelectMany(visible => s_versionPeople.Select(person => (visible, person.Login))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, string> ManagedVersionPeople => new(
        s_displayVisibilities.SelectMany(visible => s_versionPeople
            .Where(person => person.Managed)
            .Select(person => (visible, person.Login))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, string> VersionFragments => new(
        s_displayVisibilities.SelectMany(visible => s_versionFragments.Select(op => (visible, op))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, string, string> VersionComparisons => new(
        s_displayVisibilities.SelectMany(visible
            => s_versionComparisons.Select(row => (visible, row.Op, row.Boundary))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, string> VersionSortDirections => new(
        s_displayVisibilities.SelectMany(visible => s_sortDirections.Select(direction => (visible, direction))));

    [Fact]
    public async Task GetUsers_VersionSortWithoutAGrant_ReturnsTheSameErrorAfterAManagerAssignment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var core = ScimIdentitySchemas.User.Id;
        var (id, _) = await CreateResourceAsync(
            "Users",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { core },
                    userName = "supervisor",
                    displayName = "Supervisor",
                }),
            VersionWriter,
            cancellationToken);

        App.Services.GetRequiredService<Access>()
            .HiddenManagerId = id;

        var before = await ReadVersionSortErrorAsync(cancellationToken);
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var body = new Dictionary<string, object>
        {
            ["schemas"] = new[] { core, enterprise },
            ["userName"] = "employee",
            [enterprise] = new { manager = new { value = id } },
        };

        // Act
        using var assigned = await SendAsync(
            HttpMethod.Post,
            "Users",
            VersionWriter,
            JsonSerializer.Serialize(body),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, assigned.StatusCode);
        Assert.Equal(before, await ReadVersionSortErrorAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(VersionPeople))]
    public async Task GetUser_EmployeeWithHiddenManagerDisplay_ReturnsTheETagAsMetaVersion(
        bool visible,
        string login
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var actor = VersionReader(visible);
        var ids = await CreateVersionPeopleAsync(cancellationToken);

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, "Users/" + ids[login], actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var direct = await ReadAsync(fetched, cancellationToken);
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(fetched.Headers.ETag)
                .ToString(),
            direct
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ManagedVersionPeople))]
    public async Task GetUser_ManagedEmployee_ReturnsTheManagerDisplayOnlyWhenTheCallerMaySeeIt(
        bool visible,
        string login
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ids = await CreateVersionPeopleAsync(cancellationToken);

        // Act
        using var fetched = await SendAsync(
            HttpMethod.Get,
            "Users/" + ids[login],
            VersionReader(visible),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var direct = await ReadAsync(fetched, cancellationToken);
        var manager = direct
            .RootElement
            .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
            .GetProperty("manager");

        Assert.Equal(visible, manager.TryGetProperty("displayName", out _));
    }

    [Theory]
    [MemberData(nameof(VersionFragments))]
    public async Task GetUsers_VersionFragmentFilter_MatchesTheTagsTheClientWasIssued(
        bool visible,
        string op
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var actor = VersionReader(visible);
        var tags = await ReadVersionTagsAsync(
            actor,
            await CreateVersionPeopleAsync(cancellationToken),
            cancellationToken);

        var anchor = tags["person-a"];
        var part = op switch
        {
            "sw" => anchor[..24],
            "co" => anchor[8..32],
            _ => anchor[8..],
        };

        var expected = tags
            .Where(item => op switch
            {
                "sw" => item.Value.StartsWith(part, StringComparison.Ordinal),
                "co" => item.Value.Contains(part, StringComparison.Ordinal),
                _ => item.Value.EndsWith(part, StringComparison.Ordinal),
            })
            .Select(item => item.Key);

        // Act
        using var response = await SearchVersionsAsync(actor, op, part, cancellationToken);

        // Assert
        await AssertVersionSetAsync(response, tags, expected, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(VersionComparisons))]
    public async Task GetUsers_VersionComparisonFilter_MatchesTheTagsTheClientWasIssued(
        bool visible,
        string op,
        string boundary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var actor = VersionReader(visible);
        var tags = await ReadVersionTagsAsync(
            actor,
            await CreateVersionPeopleAsync(cancellationToken),
            cancellationToken);

        var anchor = tags["person-a"];
        var value = boundary switch
        {
            "anchor" => anchor,
            "accent" => anchor[..24] + "\u00e9",
            _ => anchor[..56] + "A",
        };

        var expected = tags
            .Where(item =>
            {
                var comparison = ScimStringComparison.CompareKeys(item.Value, value);

                return op switch
                {
                    "gt" => comparison > 0,
                    "ge" => comparison >= 0,
                    "lt" => comparison < 0,
                    _ => comparison <= 0,
                };
            })
            .Select(item => item.Key);

        // Act
        using var response = await SearchVersionsAsync(actor, op, value, cancellationToken);

        // Assert
        await AssertVersionSetAsync(response, tags, expected, cancellationToken);
    }

    // WHY: Cursor paging is a state sequence: each page's nextCursor is the input of the next request, and the contract
    // is that the pages together return every person once in the order of the tags the client was issued.
    [Theory]
    [MemberData(nameof(VersionSortDirections))]
    public async Task GetUsers_SortedByVersionWithCursor_PagesInTheOrderOfTheIssuedTags(
        bool visible,
        string direction
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var actor = VersionReader(visible);
        var tags = await ReadVersionTagsAsync(
            actor,
            await CreateVersionPeopleAsync(cancellationToken),
            cancellationToken);

        var ordered = tags
            .OrderBy(item => item.Value, Comparer<string>.Create(ScimStringComparison.CompareKeys))
            .Select(item => item.Key)
            .ToArray();

        var expected = direction == "ascending"
            ? ordered
            : ordered
                .Reverse()

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

        var target = "Users?sortBy=meta.version&sortOrder="
            + direction
            + "&count=1&filter="
            + Uri.EscapeDataString("userName sw \"person-\"")
            + "&cursor=";

        var pages = new List<(string? Name, string? Version, bool HasNext)>();

        // Act
        string? cursor = null;
        for (var index = 0; index < expected.Length; index++)
        {
            using var response = await SendAsync(
                HttpMethod.Get,
                target + Uri.EscapeDataString(cursor ?? ""),
                actor,
                cancellationToken);

            RequireOutcome(HttpStatusCode.OK, response.StatusCode);
            using var page = await ReadAsync(response, cancellationToken);
            var item = page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray()
                .Single();

            cursor = page.RootElement.TryGetProperty("nextCursor", out var next)
                ? next.GetString()
                : null;

            pages.Add(
                (item
                    .GetProperty("userName")
                    .GetString(), item
                    .GetProperty("meta")
                    .GetProperty("version")
                    .GetString(), !string.IsNullOrEmpty(cursor)));
        }

        // Assert
        Assert.Equal(expected, pages.Select(page => page.Name));
        Assert.Equal(expected.Select(name => tags[name]), pages.Select(page => page.Version));
        Assert.Equal(expected.Select((_, index) => index + 1 < expected.Length), pages.Select(page => page.HasNext));
    }

    private static string VersionReader(
        bool visible
    ) => visible
        ? VersionWriter
        : "cache-no-store";

    private async Task<string> ReadVersionSortErrorAsync(
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            "Users?sortBy=meta.version&count=0",
            "cache-no-store",
            cancellationToken);

        RequireOutcome(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);

        return Assert.IsType<string>(
            error
                .RootElement
                .GetProperty("detail")
                .GetString(),
            exactMatch: false);
    }

    private async Task<Dictionary<string, string>> CreateVersionPeopleAsync(
        CancellationToken cancellationToken
    )
    {
        var core = ScimIdentitySchemas.User.Id;
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var (managerId, _) = await CreateResourceAsync(
            "Users",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { core },
                    userName = "supervisor",
                    displayName = "M\u00fcller \"O'Neil\" \U0001F9D1",
                }),
            VersionWriter,
            cancellationToken);

        var grants = App.Services.GetRequiredService<Access>();
        grants.AllSearchManagers = new ScimManagerDisplayTargets([managerId]);
        grants.LimitedSearchManagers = new ScimManagerDisplayTargets([]);
        grants.HiddenManagerId = managerId;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (login, managed) in s_versionPeople)
        {
            var body = new Dictionary<string, object>
            {
                ["schemas"] = managed
                    ? new[] { core, enterprise }
                    : new[] { core },
                ["userName"] = login,
            };

            if (managed)
            {
                var reference = login == "person-a"
                    ? new Dictionary<string, string> { ["value"] = managerId }
                    : new Dictionary<string, string> { ["$ref"] = "Users/" + managerId };

                body[enterprise] = new { manager = reference };
            }

            var (id, _) = await CreateResourceAsync(
                "Users",
                JsonSerializer.Serialize(body),
                VersionWriter,
                cancellationToken);

            ids.Add(login, id);
        }

        return ids;
    }

    private async Task<Dictionary<string, string>> ReadVersionTagsAsync(
        string actor,
        Dictionary<string, string> ids,
        CancellationToken cancellationToken
    )
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (login, id) in ids)
        {
            using var fetched = await SendAsync(HttpMethod.Get, "Users/" + id, actor, cancellationToken);
            RequireOutcome(HttpStatusCode.OK, fetched.StatusCode);
            tags.Add(
                login,
                Assert
                    .IsType<EntityTagHeaderValue>(fetched.Headers.ETag, exactMatch: false)
                    .ToString());
        }

        return tags;
    }

    private Task<HttpResponseMessage> SearchVersionsAsync(
        string actor,
        string op,
        string value,
        CancellationToken cancellationToken
    )
    {
        var filter = "userName sw \"person-\" and meta.version " + op + " " + JsonSerializer.Serialize(value);

        return SendAsync(
            HttpMethod.Get,
            "Users?startIndex=1&sortBy=userName&filter=" + Uri.EscapeDataString(filter),
            actor,
            cancellationToken);
    }

    private static async Task AssertVersionSetAsync(
        HttpResponseMessage response,
        Dictionary<string, string> tags,
        IEnumerable<string> expected,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        var names = expected
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            names.Length,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var rows = page.RootElement.TryGetProperty("Resources", out var array)
            ? array
                .EnumerateArray()
                .ToArray()
            : [];

        Assert.Equal(
            names,
            rows.Select(row => row
                .GetProperty("userName")
                .GetString()));

        Assert.All(
            rows,
            row => Assert.Equal(
                tags[Assert.IsType<string>(
                    row
                        .GetProperty("userName")
                        .GetString(),
                    exactMatch: false)],
                row
                    .GetProperty("meta")
                    .GetProperty("version")
                    .GetString()));
    }
}
