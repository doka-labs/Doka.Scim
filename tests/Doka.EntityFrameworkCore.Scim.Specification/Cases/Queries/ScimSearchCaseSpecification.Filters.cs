namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FullWidthPrefixActiveAndExternalId_FindsAliceWithHerDirectGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var matched = await lab.FindAsync(
            SearchLab.Request with
            {
                Filter = Parse("userName sw \"\uFF21\uFF2C\" and active eq true and externalId eq \"E:1\""),
            });

        // Assert
        Assert.Equal(
            lab.Id("alice"),
            Assert.Single(matched.Resources)
                .Id);

        Assert.Equal(1, matched.TotalResults);
        var membership = Assert.Single(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(matched.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("groups")
                .EnumerateArray());

        Assert.Equal(
            lab.GroupId,
            membership
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "direct",
            membership
                .GetProperty("type")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_StartIndexThreeWithAPageOfOne_ReturnsAlice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var offset = await lab.FindAsync(
            SearchLab.Request with
            {
                StartIndex = 3,
                Count = 1,
            });

        // Assert
        Assert.Equal(
            lab.Id("alice"),
            Assert.Single(offset.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_AllowedIdsWithoutAPage_CountsOnlyThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var restricted = await lab.FindAsync(
            SearchLab.Request with
            {
                AllowedIds = lab.Ids("bob carol"),
                Count = 0,
            });

        // Assert
        Assert.Equal(2, restricted.TotalResults);
        Assert.Empty(restricted.Resources);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_HiddenExternalId_OmitsItFromEveryRow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var masked = await lab.FindAsync(SearchLab.Request with { CanReadField = (_, path) => path != "externalId" });

        // Assert
        Assert.All(masked.Resources, item => Assert.Null(item.ExternalId));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnAHiddenExternalId_Returns403WithoutAnyRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        lab.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            HiddenExternalId() with { Filter = Parse("externalId pr") }));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Empty(lab.Observer.Reads);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortByAHiddenExternalId_Returns403WithoutAnyRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        lab.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(HiddenExternalId() with { SortBy = "externalId" }));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Empty(lab.Observer.Reads);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ActiveEqualToNull_FindsTheUsersWithoutActive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var nulls = await lab.FindAsync(
            SearchLab.Request with
            {
                Filter = Parse("active eq null"),
                Count = 5,
            });

        // Assert
        Assert.Equal(
            lab.Ids("carol dan"),
            nulls
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_Groups_ReturnsTheGroupWithAliceAsMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var groups = await lab.FindAsync(SearchLab.Request with { ResourceType = ScimIdentityResourceTypes.Group });

        // Assert
        Assert.Equal(
            "Group name",
            Assert.Single(groups.Resources)
                .DisplayName);

        var member = Assert.Single(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(groups.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            lab.Id("alice"),
            member
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_GroupsWithoutReadableMemberValues_ProjectsOnlyTheMemberType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var projection = await lab.FindAsync(
            SearchLab.Request with
            {
                ResourceType = ScimIdentityResourceTypes.Group,
                CanReadField = (_, path) => path != "members.value",
            });

        // Assert
        var member = Assert.Single(
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(projection.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.False(member.TryGetProperty("value", out _));
        Assert.Equal(
            "User",
            member
                .GetProperty("type")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_CreatedSinceTheFirstUser_FindsAllFourUsers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var before = lab
            .Users["alice"]
            .Created
            .ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

        // Act
        var dates = await lab.FindAsync(SearchLab.Request with { Filter = Parse($"meta.created ge \"{before}\"") });

        // Assert
        Assert.Equal(4, dates.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RepresentationWithoutTheDefaultedField_WritesTheDefaultOfTheWriter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var defaultUser = await CreateDefaultUserAsync(lab);

        // Act
        var lastWritten = await ReplaceDefaultUserAsync(lab, defaultUser);

        // Assert
        Assert.Equal(
            "Original default",
            lastWritten
                .Resource
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines("displayName pr and displayName eq \"Original default\"", 1)]
    [DatabaseLines("displayName eq \"Later default\"", 0)]
    public async Task SearchAsync_DisplayNameUnderALaterPutPolicy_MatchesTheDefaultLastWritten(
        int databaseLevel,
        int efLevel,
        string filter,
        int matches
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var defaultUser = await CreateDefaultUserAsync(lab);
        await ReplaceDefaultUserAsync(lab, defaultUser);

        // Act
        var page = await lab.FindAsync(
            SearchLab.Request with
            {
                Scope = ScimSearchCaseValues.LaterReader,
                Filter = Parse(filter),
            });

        // Assert
        Assert.Equal(
            Enumerable
                .Repeat(defaultUser, matches)
                .ToArray(),
            page
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines("fu\u00dfball", "sharp")]
    [DatabaseLines("FUSSBALL", "double")]
    public async Task SearchAsync_UserNameUnderPrecisPreparation_FindsOnlyTheExactSpelling(
        int databaseLevel,
        int efLevel,
        string candidate,
        string expected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var names = new ScimProvisioningScope("tenant", "precis", "writer");
        var created = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sharp"] = (await lab.Store.CreateUserAsync(names, new ScimUserCreate("Fu\u00dfball"), lab.Token)).Id,
            ["double"] = (await lab.Store.CreateUserAsync(names, new ScimUserCreate("fussball"), lab.Token)).Id,
        };

        // Act
        var matches = await lab.FindAsync(
            SearchLab.Request with
            {
                Scope = names,
                Filter = Parse("userName eq " + JsonSerializer.Serialize(candidate)),
            });

        // Assert
        Assert.Equal(1, matches.TotalResults);
        Assert.Equal(
            created[expected],
            Assert.Single(matches.Resources)
                .Id);
    }

    private static ScimIdentitySearchRequest HiddenExternalId() => SearchLab.Request with
    {
        CanReadField = (_, path) => path != "externalId",
    };

    private static async Task<string> CreateDefaultUserAsync(
        SearchLab lab
    ) => (await lab.Store.CreateUserAsync(
        ScimSearchCaseValues.DefaultWriter,
        new ScimUserCreate("default-user", null, "Before"),
        lab.Token)).Id;

    private static Task<ScimResourceSnapshot> ReplaceDefaultUserAsync(
        SearchLab lab,
        string id
    ) => lab.Store.ReplaceAsync(
        ScimSearchCaseValues.DefaultWriter,
        ScimIdentityResourceTypes.User,
        id,
        OmittedDisplayName(),
        null,
        lab.Token);

    private static ScimResourceInput OmittedDisplayName() => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                userName = "default-user",
            }),
        ScimIdentityResourceTypes.User);
}
