namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VersionTagOfAUser_FindsThatUserWithTheTag(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var tag = DanTag(lab, ScimSearchCaseValues.Variant);

        // Act
        var page = await lab.FindAsync(ByVersion(tag));

        // Assert
        Assert.Equal(
            tag,
            VersionOf(
                Assert.Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))));

        Assert.Equal(1, page.TotalResults);
        Assert.Equal(
            lab.Id("dan"),
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VersionTagUnderAnotherVariant_FindsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var tag = DanTag(lab, ScimSearchCaseValues.Variant);

        // Act
        var page = await lab.FindAsync(ByVersion(tag) with { VersionVariant = new string('c', 64) });

        // Assert
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SuffixOfAVersionTag_FindsThatUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var tag = DanTag(lab, ScimSearchCaseValues.Variant);

        // Act
        var page = await lab.FindAsync(
            ByVersion(tag) with { Filter = Parse("meta.version ew " + JsonSerializer.Serialize(tag[^13..])) });

        // Assert
        Assert.Equal(
            lab.Id("dan"),
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByVersion_OrdersTheUsersByTheSortKeysOfTheirTags(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(
            ByVersion("unused") with
            {
                Filter = null,
                Count = 5,
            });

        // Assert
        var tags = page
            .Resources
            .Select(resource => ScimResourceVersion.Tag(
                ScimSearchCaseValues.Variant,
                ScimResourceVersion.Token(
                    ScimSearchCaseValues.SearchLab.Scope,
                    "User",
                    resource.Id,
                    resource.Revision)))
            .ToArray();

        Assert.Equal(
            tags
                .Order(Comparer<string>.Create(ScimStringComparison.CompareKeys))
                .ToArray(),
            tags);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VariantHidingTheUserName_ReturnsItsUserWithoutTheUserName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var rows = await lab.FindAsync(Masked(lab));

        // Assert
        Assert.Equal(4, rows.TotalResults);
        Assert.Null(
            rows.Resources.Single(row => row.Id == lab.Id("dan"))
                .UserName);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByAFieldTheVariantHides_LeavesOutItsUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var rows = await lab.FindAsync(Masked(lab) with { SortBy = "userName" });

        // Assert
        Assert.Equal(3, rows.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NegatedFilterOnAFieldTheVariantHides_LeavesOutItsUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var rows = await lab.FindAsync(Masked(lab) with { Filter = Parse("not (userName eq \"carol\")") });

        // Assert
        Assert.Equal(2, rows.TotalResults);
        Assert.DoesNotContain(rows.Resources, row => row.Id == lab.Id("dan"));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VersionTagOfTheVariant_FindsItsUserWithThatTag(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var restrictedTag = DanTag(lab, new string('d', 64));

        // Act
        var page = await lab.FindAsync(
            Masked(lab) with
            {
                SortBy = "meta.version",
                Filter = Parse("meta.version eq " + JsonSerializer.Serialize(restrictedTag)),
            });

        // Assert
        Assert.Equal(
            lab.Id("dan"),
            Assert.Single(page.Resources)
                .Id);

        Assert.Equal(
            restrictedTag,
            VersionOf(
                Assert.Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VariantHidingVersionAndLocation_OmitsBothFromTheMetadataOfItsUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var masked = Masked(lab);
        var hidden = Assert
                .IsType<IReadOnlyList<ScimSearchFieldVariant>>(masked.FieldVariants, exactMatch: false)[0] with
            {
                CanReadField = (_, field) => field is not ("meta.version" or "meta.location"),
            };

        // Act
        var page = await lab.FindAsync(
            masked with
            {
                Scope = ScimSearchCaseValues.SearchLab.Scope.WithServiceBase(new Uri("https://scim.example/v2/")),
                FieldVariants = [hidden],
            });

        // Assert
        var meta = Assert
            .IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false)
            .Single(snapshot => snapshot
                    .Resource
                    .GetProperty("id")
                    .GetString()
                == lab.Id("dan"))
            .Resource
            .GetProperty("meta");

        Assert.False(meta.TryGetProperty("version", out _));
        Assert.False(meta.TryGetProperty("location", out _));
    }

    private static string? VersionOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
        .Resource
        .GetProperty("meta")
        .GetProperty("version")
        .GetString();

    private static string DanTag(
        SearchLab lab,
        string variant
    ) => ScimResourceVersion.Tag(
        variant,
        ScimResourceVersion.Token(
            ScimSearchCaseValues.SearchLab.Scope,
            "User",
            lab.Id("dan"),
            lab.Users["dan"].Revision));

    private static ScimIdentitySearchRequest ByVersion(
        string tag
    ) => SearchLab.Request with
    {
        Filter = Parse("meta.version eq " + JsonSerializer.Serialize(tag)),
        SortBy = "meta.version",
        VersionVariant = ScimSearchCaseValues.Variant,
    };

    /// <summary>Gets a page in which dan is seen through a variant that hides the user name and external id.</summary>
    private static ScimIdentitySearchRequest Masked(
        SearchLab lab
    ) => SearchLab.Request with
    {
        FieldVariants =
        [
            new ScimSearchFieldVariant(
                new HashSet<string>(StringComparer.Ordinal) { lab.Id("dan") },
                _ => true,
                (_, field) => field is not ("userName" or "externalId"),
                new string('d', 64)),
        ],
        SortBy = "id",
        Count = 5,
        VersionVariant = ScimSearchCaseValues.Variant,
    };
}
