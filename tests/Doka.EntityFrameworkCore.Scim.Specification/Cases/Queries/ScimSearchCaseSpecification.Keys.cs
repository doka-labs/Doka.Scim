namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    private const string ReadingPath = "urn:EXAMPLE:Measure:READING";

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ExtensionFilterWithoutTheSchemaRight_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        _ = await CreateReadingsAsync(lab);

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(ReadingRequest() with { CanReadSchema = null }));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_EqualityOnAHugeDecimal_FindsBothEqualReadings(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var readings = await CreateReadingsAsync(lab);

        // Act
        var equal = await lab.FindAsync(ReadingRequest());

        // Assert
        Assert.Equal(2, equal.TotalResults);
        Assert.Equal(
            TiedReadings(readings),
            equal
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstPageSortedByHugeDecimals_ReturnsTheLowestAndTheFirstTiedReading(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var readings = await CreateReadingsAsync(lab);

        // Act
        var first = await lab.FindAsync(
            ReadingRequest() with
            {
                Filter = null,
                Count = 2,
            });

        // Assert
        Assert.Equal(4, first.TotalResults);
        Assert.Equal(
            [readings[0], TiedReadings(readings)[0]],
            first
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondPageSortedByHugeDecimals_ReturnsTheOtherTiedAndTheHighestReading(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var readings = await CreateReadingsAsync(lab);
        var first = await lab.FindAsync(
            ReadingRequest() with
            {
                Filter = null,
                Count = 2,
            });

        // Act
        var second = await lab.FindAsync(
            ReadingRequest() with
            {
                Filter = null,
                Count = 2,
                After = first.Next,
            });

        // Assert
        Assert.Equal(
            [TiedReadings(readings)[1], readings[3]],
            second
                .Resources
                .Select(row => row.Id)
                .ToArray());

        Assert.Null(second.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SharedExternalId_ReturnsTheFirstOfTheTwoUsersOfTheSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);

        // Act
        var page = await lab.FindAsync(PartnerRequest());

        // Assert
        Assert.Equal(2, page.TotalResults);
        Assert.Equal(
            partners["first"],
            Assert.Single(page.Resources)
                .Id);

        Assert.NotNull(page.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondPageOfTheSharedExternalId_ReturnsTheSecondUserAsTheLast(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);
        var page = await lab.FindAsync(PartnerRequest());

        // Act
        var next = await lab.FindAsync(PartnerRequest() with { After = page.Next });

        // Assert
        Assert.Equal(
            partners["second"],
            Assert.Single(next.Resources)
                .Id);

        Assert.Null(next.Next);
    }

    [Theory]
    [DatabaseLines("tenant", "other-partners", "other-source")]
    [DatabaseLines("other-tenant", "partners", "other-tenant")]
    public async Task SearchAsync_SharedExternalIdInAnotherSourceOrTenant_FindsOnlyTheUserThere(
        int databaseLevel,
        int efLevel,
        string tenant,
        string source,
        string expected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);

        // Act
        var isolated = await lab.FindAsync(
            PartnerRequest() with { Scope = new ScimProvisioningScope(tenant, source, "writer") });

        // Assert
        Assert.Equal(1, isolated.TotalResults);
        Assert.Equal(
            partners[expected],
            Assert.Single(isolated.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_LowercaseExternalId_FindsOnlyTheExactSpelling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);

        // Act
        var exact = await lab.FindAsync(PartnerRequest() with { Filter = Parse("externalId eq \"ext-17\"") });

        // Assert
        Assert.Equal(
            partners["lowercase"],
            Assert.Single(exact.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_GroupsWithTheSharedExternalId_FindsTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);

        // Act
        var groupPage = await lab.FindAsync(PartnerUsers() with { ResourceType = ScimIdentityResourceTypes.Group });

        // Assert
        Assert.Equal(1, groupPage.TotalResults);
        Assert.Equal(
            partners["group"],
            Assert.Single(groupPage.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RootWithTheSharedExternalId_FindsBothUsersAndTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);
        var users = PartnerUsers();

        // Act
        var root = await lab.Search.SearchAsync(
            [users, users with { ResourceType = ScimIdentityResourceTypes.Group }],
            lab.Token);

        // Assert
        Assert.Equal(3, root.TotalResults);
        Assert.Equal(
            new[] { partners["first"], partners["second"], partners["group"] }
                .Order(StringComparer.Ordinal)
                .ToArray(),
            root
                .Resources
                .Select(row => row.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SharedExternalIdWithinAllowedIds_FindsOnlyTheAllowedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);

        // Act
        var restricted = await lab.FindAsync(PartnerRequest() with { AllowedIds = [partners["second"]] });

        // Assert
        Assert.Equal(1, restricted.TotalResults);
        Assert.Equal(
            partners["second"],
            Assert.Single(restricted.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SharedExternalIdAfterTheFirstUserWasDeleted_FindsTheSecondUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);
        await DeleteFirstPartnerAsync(lab, partners);

        // Act
        var retained = await lab.FindAsync(PartnerRequest());

        // Assert
        Assert.Equal(1, retained.TotalResults);
        Assert.Equal(
            partners["second"],
            Assert.Single(retained.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_NameAndExternalIdOfADeletedUser_AssignsANewId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var partners = await CreatePartnersAsync(lab);
        await DeleteFirstPartnerAsync(lab, partners);

        // Act
        var replacement = await lab.Store.CreateUserAsync(
            ScimSearchCaseValues.PartnerWriter,
            new ScimUserCreate("alpha", "EXT-17"),
            lab.Token);

        // Assert
        Assert.NotEqual(partners["first"], replacement.Id);
        var reused = await lab.FindAsync(PartnerRequest() with { Count = 2 });
        Assert.Equal(
            new[] { replacement.Id, partners["second"] },
            reused
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    /// <summary>
    /// Gets a page of readings equal to the second value, sorted by reading, with the schema readable.
    /// </summary>
    private static ScimIdentitySearchRequest ReadingRequest() => new(
        ScimSearchCaseValues.ReadingScope,
        ScimSearchCaseValues.MeasuredUser,
        Parse(ReadingPath + " eq " + ScimSearchCaseValues.Readings[1]),
        ReadingPath,
        false,
        1,
        4,
        true,
        null,
        (schema, field) => schema == ScimSearchCaseValues.MeasuredUser.BaseSchema.Id
            || (schema == ScimSearchCaseValues.Measure.Id && field == "reading"),
        null,
        CanReadSchema: schema => schema == ScimSearchCaseValues.MeasuredUser.BaseSchema.Id
            || schema == ScimSearchCaseValues.Measure.Id);

    private static string[] TiedReadings(
        List<string> readings
    ) => readings
        .Skip(1)
        .Take(2)
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static async Task<List<string>> CreateReadingsAsync(
        SearchLab lab
    )
    {
        List<string> ids = [];
        var userSchema = ScimSearchCaseValues.MeasuredUser.BaseSchema.Id;
        var measureSchema = ScimSearchCaseValues.Measure.Id;
        foreach (var value in ScimSearchCaseValues.Readings)
        {
            var json = """{"schemas":"""
                + $$$"""["{{{userSchema}}}","{{{measureSchema}}}"],"userName":"""
                + JsonSerializer.Serialize("member-" + ids.Count.ToString(CultureInfo.InvariantCulture))
                + ","
                + JsonSerializer.Serialize(ScimSearchCaseValues.Measure.Id)
                + $$$""":{"reading":{{{value}}} } }""";

            var input = ScimResourceInputValidator.Parse(
                Encoding.UTF8.GetBytes(json),
                ScimSearchCaseValues.MeasuredUser);

            var created = await lab.Store.CreateAsync(
                ScimSearchCaseValues.ReadingScope,
                ScimSearchCaseValues.MeasuredUser,
                input,
                lab.Token);

            ids.Add(
                created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created reading has no id."));
        }

        return ids;
    }

    private static Task DeleteFirstPartnerAsync(
        SearchLab lab,
        Dictionary<string, string> partners
    ) => lab.Store.DeleteAsync(
        ScimSearchCaseValues.PartnerWriter,
        ScimIdentityResourceTypes.User,
        partners["first"],
        null,
        lab.Token);

    /// <summary>Gets a page of one partner user with the shared external id, sorted by user name.</summary>
    private static ScimIdentitySearchRequest PartnerRequest() => new(
        new ScimProvisioningScope("tenant", "partners", "reader"),
        ScimIdentityResourceTypes.User,
        Parse("externalId eq \"EXT-17\""),
        "userName",
        false,
        1,
        1,
        true,
        null,
        (_, _) => true,
        null);

    private static ScimIdentitySearchRequest PartnerUsers() => PartnerRequest() with
    {
        SortBy = "id",
        Count = 5,
    };

    /// <summary>Creates users and a group that share an external id, in the partner source and beside it.</summary>
    private static async Task<Dictionary<string, string>> CreatePartnersAsync(
        SearchLab lab
    )
    {
        const string key = "EXT-17";
        var store = lab.Store;

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["first"] =
                (await store.CreateUserAsync(
                    ScimSearchCaseValues.PartnerWriter,
                    new ScimUserCreate("alpha", key),
                    lab.Token)).Id,
            ["second"] =
                (await store.CreateUserAsync(
                    ScimSearchCaseValues.PartnerWriter,
                    new ScimUserCreate("beta", key),
                    lab.Token)).Id,
            ["lowercase"] =
                (await store.CreateUserAsync(
                    ScimSearchCaseValues.PartnerWriter,
                    new ScimUserCreate("lowercase", "ext-17"),
                    lab.Token)).Id,
            ["other-source"] =
                (await store.CreateUserAsync(
                    new ScimProvisioningScope("tenant", "other-partners", "writer"),
                    new ScimUserCreate("alpha", key),
                    lab.Token)).Id,
            ["other-tenant"] = (await store.CreateUserAsync(
                new ScimProvisioningScope("other-tenant", "partners", "writer"),
                new ScimUserCreate("alpha", key),
                lab.Token)).Id,
            ["group"] = (await store.CreateGroupAsync(
                ScimSearchCaseValues.PartnerWriter,
                new ScimGroupCreate("shared-key", key),
                lab.Token)).Id,
        };
    }
}
