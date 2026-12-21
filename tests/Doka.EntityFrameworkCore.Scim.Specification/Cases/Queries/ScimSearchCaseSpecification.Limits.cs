namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    private const string EmployeeNumberPresent =
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeNumber pr";

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_HundredAlternatives_FindsTheOnlyMatchingUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var wide = await lab.FindAsync(SearchLab.Request with { Filter = Parse(WideFilter()) });

        // Assert
        Assert.Equal(1, wide.TotalResults);
        Assert.Equal(
            lab.Id("bob"),
            Assert.Single(wide.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NestingAtTheDefaultDepthLimit_FindsTheMatchingUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var atLimit = await lab.FindAsync(SearchLab.Request with { Filter = Parse(Nested()) });

        // Assert
        Assert.Equal(1, atLimit.TotalResults);
        Assert.Equal(
            lab.Id("bob"),
            Assert.Single(atLimit.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NestingBeyondTheDefaultDepthWithRaisedLimits_NegatesTheMatch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var expanded = ScimFilterParser.TryParse(
            "not (" + Nested() + ")",
            out var deep,
            out _,
            new ScimFilterLimits(maximumDepth: 33))
            ? deep
            : throw new InvalidOperationException("The deeper filter does not parse under the raised limit.");

        // Act
        var page = await lab.FindAsync(
            SearchLab.Request with
            {
                Filter = expanded,
                Count = 5,
            });

        // Assert
        Assert.Equal(3, page.TotalResults);
        Assert.Equal(
            lab
                .Ids("alice carol dan")
                .Order()
                .ToArray(),
            page
                .Resources
                .Select(row => row.Id)
                .Order()
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterAtEveryDefaultLimit_FindsTheMatchingUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(SearchLab.Request with { Filter = Parse(FullBudget()) });

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Equal(
            lab.Id("bob"),
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("displayName pr")]
    [DatabaseLines(EmployeeNumberPresent)]
    public async Task SearchAsync_FilterOnAnUnreadableFieldOrSchema_Returns403WithoutCounting(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        lab.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(Confidential() with { Filter = Parse(filter) }));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.DoesNotContain(lab.Observer.Reads, sql => sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ReadableFilterWithConfidentialFieldsAndNoPage_CountsWithoutResources(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(Confidential() with { Filter = Parse("userName eq \"bob\"") });

        // Assert
        Assert.Equal(1, page.TotalResults);
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines("", false, "meta pr", 0)]
    [DatabaseLines("", false, "meta eq null", 4)]
    [DatabaseLines("", false, "meta ne null", 0)]
    [DatabaseLines("meta.created", false, "meta pr", 4)]
    [DatabaseLines("meta.created", false, "meta eq null", 0)]
    [DatabaseLines("meta.created", false, "meta ne null", 4)]
    [DatabaseLines("meta.location", false, "meta pr", 0)]
    [DatabaseLines("meta.location", false, "meta eq null", 4)]
    [DatabaseLines("meta.location", false, "meta ne null", 0)]
    [DatabaseLines("meta.location", true, "meta pr", 4)]
    [DatabaseLines("meta.location", true, "meta eq null", 0)]
    [DatabaseLines("meta.location", true, "meta ne null", 4)]
    public async Task SearchAsync_MetadataPresenceUnderAFieldPolicy_CountsOnlyUsersWithReadableMetadata(
        int databaseLevel,
        int efLevel,
        string visibleChild,
        bool withBase,
        string expression,
        int total
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(Metadata(visibleChild, withBase) with { Filter = Parse(expression) });

        // Assert
        Assert.Equal(total, page.TotalResults);
        Assert.Equal(
            total,
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false)
                .Count);
    }

    [Theory]
    [DatabaseLines("meta.created", false)]
    [DatabaseLines("meta.location", true)]
    public async Task SearchAsync_ReadableMetadataChild_ReturnsOnlyThatChild(
        int databaseLevel,
        int efLevel,
        string visibleChild,
        bool withBase
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(Metadata(visibleChild, withBase) with { Filter = Parse("meta pr") });

        // Assert
        Assert.All(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false),
            snapshot =>
            {
                var child = Assert.Single(
                    snapshot
                        .Resource
                        .GetProperty("meta")
                        .EnumerateObject());

                Assert.Equal(visibleChild, "meta." + child.Name);
            });
    }

    [Theory]
    [DatabaseLines("", false)]
    [DatabaseLines("meta.location", false)]
    public async Task SearchAsync_UnreadableMetadata_ReturnsSnapshotsWithoutMeta(
        int databaseLevel,
        int efLevel,
        string visibleChild,
        bool withBase
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(Metadata(visibleChild, withBase) with { Filter = Parse("meta eq null") });

        // Assert
        Assert.All(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false),
            snapshot => Assert.False(snapshot.Resource.TryGetProperty("meta", out _)));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_PresentMetadataWithAHiddenVariant_FindsTheOtherUsers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(MixedMetadata(lab, "dan") with { Filter = Parse("meta pr") });

        // Assert
        Assert.Equal(3, page.TotalResults);
        Assert.Equal(
            lab
                .Ids("alice bob carol")
                .Order()
                .ToArray(),
            page
                .Resources
                .Select(row => row.Id)
                .Order()
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_AbsentMetadataWithAHiddenVariant_FindsTheHiddenUserWithoutMeta(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var page = await lab.FindAsync(MixedMetadata(lab, "dan") with { Filter = Parse("meta eq null") });

        // Assert
        Assert.Equal(1, page.TotalResults);
        var hidden = Assert.Single(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false));

        Assert.Equal(
            lab.Id("dan"),
            hidden
                .Resource
                .GetProperty("id")
                .GetString());

        Assert.False(hidden.Resource.TryGetProperty("meta", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstMetadataPageWithTheLeadingUserHidden_SkipsTheHiddenUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var ordered = lab
            .Ids("alice bob carol dan")
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Act
        var page = await lab.FindAsync(PagedMetadata(ordered[0]));

        // Assert
        Assert.Equal(3, page.TotalResults);
        Assert.Equal(
            ordered[1..3],
            page
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_LastMetadataPageByCursorOrOffset_ReturnsTheLastUser(
        int databaseLevel,
        int efLevel,
        bool byOffset
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var ordered = lab
            .Ids("alice bob carol dan")
            .Order(StringComparer.Ordinal)
            .ToArray();

        var paged = PagedMetadata(ordered[0]);
        var first = await lab.FindAsync(paged);
        var requests = new Dictionary<bool, ScimIdentitySearchRequest>
        {
            [false] = paged with { After = first.Next },
            [true] = paged with { StartIndex = 3 },
        };

        // Act
        var lastPage = await lab.FindAsync(requests[byOffset]);

        // Assert
        Assert.Equal(3, lastPage.TotalResults);
        Assert.Equal(
            ordered[3],
            Assert.Single(lastPage.Resources)
                .Id);

        Assert.Null(lastPage.Next);
    }

    private static string[] Alternatives()
    {
        var absent = Enumerable
            .Range(1, 99)
            .Select(index => FormattableString.Invariant($"userName eq \"absent{index}\""))
            .ToArray();

        return [.. absent, "userName eq \"bob\""];
    }

    private static string WideFilter() => string.Join(" or ", Alternatives());

    private static string Nested()
        => string.Concat(Enumerable.Repeat("not (", 32)) + "userName eq \"bob\"" + new string(')', 32);

    /// <summary>Fills the byte budget of a filter at the maximum depth with an id that cannot match.</summary>
    private static string FullBudget()
    {
        var prefix = new string('(', 32)
            + string.Join(
                " or ",
                Alternatives()
                    .Skip(1))
            + " or id eq \"\U0001F600";

        var suffix = "\"" + new string(')', 32);

        return prefix + new string('x', 65536 - Encoding.UTF8.GetByteCount(prefix + suffix)) + suffix;
    }

    /// <summary>
    /// Gets a count without a page by a caller that may read neither display names nor the extension.
    /// </summary>
    private static ScimIdentitySearchRequest Confidential() => SearchLab.Request with
    {
        Scope = ScimSearchCaseValues
            .SearchLab
            .Scope
            .WithSchemaReadPolicy(schema => schema != ScimSearchCaseValues.Enterprise)
            .WithReadPolicy((_, path) => path != "displayName"),
        CanReadSchema = _ => true,
        Count = 0,
        SortBy = "id",
    };

    /// <summary>Gets a page by a caller that may read only one metadata child, or none.</summary>
    private static ScimIdentitySearchRequest Metadata(
        string visibleChild,
        bool withBase
    )
    {
        var scopes = new Dictionary<bool, ScimProvisioningScope>
        {
            [false] = ScimSearchCaseValues.SearchLab.Scope,
            [true] = ScimSearchCaseValues.SearchLab.Scope.WithServiceBase(new Uri("https://scim.example/v2/")),
        };

        return SearchLab.Request with
        {
            Scope = scopes[withBase]
                .WithReadPolicy((_, field)
                    => !field.StartsWith("meta.", StringComparison.Ordinal) || field == visibleChild),
            SortBy = "id",
            Count = 5,
        };
    }

    /// <summary>Gets a page in which one user is seen through a variant that hides its metadata.</summary>
    private static ScimIdentitySearchRequest MixedMetadata(
        SearchLab lab,
        string hiddenUser
    ) => SearchLab.Request with
    {
        FieldVariants =
        [
            new ScimSearchFieldVariant(
                new HashSet<string>(StringComparer.Ordinal) { lab.Id(hiddenUser) },
                _ => true,
                (_, field) => !field.StartsWith("meta.", StringComparison.Ordinal),
                new string('e', 64)),
        ],
        Count = 5,
        SortBy = "id",
    };

    /// <summary>Gets pages of two users with present metadata in which the leading user is hidden.</summary>
    private static ScimIdentitySearchRequest PagedMetadata(
        string leadingId
    ) => SearchLab.Request with
    {
        FieldVariants =
        [
            new ScimSearchFieldVariant(
                new HashSet<string>(StringComparer.Ordinal) { leadingId },
                _ => true,
                (_, field) => !field.StartsWith("meta.", StringComparison.Ordinal),
                new string('f', 64)),
        ],
        Filter = Parse("meta pr"),
        Count = 2,
        SortBy = "id",
    };
}
