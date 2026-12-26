namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_LinkEquivalentAfterUnescaping_FindsTheFirstEntryThroughItsMatchKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        lab.Observer.Reads.Clear();

        // Act
        var page = await lab.FindAsync(
            TypedLab.Request with { Filter = Parse("links.$ref eq \"https://scim.example/Agreements%3ASigned/A\"") });

        // Assert
        Assert.Equal(
            TypedLab.IdOf(typed.Snapshots[0]),
            Assert.Single(page.Resources)
                .Id);

        Assert.Contains(
            lab.Observer.Reads,
            sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("ReferenceMatchKey", StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_LinkWithAnUnescapedColon_FindsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        _ = await TypedLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(
            TypedLab.Request with { Filter = Parse("links.$ref eq \"https://scim.example/Agreements:Signed/A\"") });

        // Assert
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EquivalentLinkOfAnotherEntry_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        _ = await TypedLab.StartAsync(lab);
        var duplicate = ScimResourceInputValidator.Parse(
            ("""{"schemas":["urn:example:2.0:Entry"],"links":"""u8
                + """[{"$ref":"https://scim.example/Agreements%3ASigned/A"}]}"""u8).ToArray(),
            ScimSearchCaseValues.TypedLab.Type);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.CreateAsync(
            ScimSearchCaseValues.TypedLab.Scope,
            ScimSearchCaseValues.TypedLab.Type,
            duplicate,
            lab.Token));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, conflict.Status);
        Assert.Equal("uniqueness", conflict.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_LinksAlreadyClaimed_ClaimsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);

        // Act
        var claimed = await typed.ActivateReferenceRuleAsync();

        // Assert
        Assert.Equal(0, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_LinkWithACorruptedSortBucket_ThrowsInvalidOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.CorruptReferenceSortBucketAsync();

        // Act
        var error = await Record.ExceptionAsync(typed.ActivateReferenceRuleAsync);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines("weight gt 1.200001e-100")]
    [DatabaseLines("stamp eq \"2000-01-01T10:00:00Z\"")]
    [DatabaseLines("stamp ne \"2000-01-01T10:00:00Z\"")]
    [DatabaseLines("stamp le \"2000-01-01T20:00:00Z\"")]
    [DatabaseLines("stamp gt \"1999-12-30T00:00:00Z\"")]
    [DatabaseLines("payload co \"EQ\"")]
    [DatabaseLines("payload sw \"AB\"")]
    [DatabaseLines("payload ew \"Ig\"")]
    [DatabaseLines("payload ew \"ESI\"")]
    [DatabaseLines("payload co \"\"")]
    [DatabaseLines("payload sw \"\"")]
    [DatabaseLines("payload ew \"\"")]
    [DatabaseLines("parts eq \"Ag\"")]
    [DatabaseLines("parts co \"AQI\"")]
    [DatabaseLines("parts sw \"AA\"")]
    [DatabaseLines("parts ew \"Ag\"")]
    [DatabaseLines("parts eq \"\"")]
    [DatabaseLines("target eq \"https://scim.example/Devices/AbC\"")]
    [DatabaseLines("target sw \"../Devices/\"")]
    [DatabaseLines("flag eq null")]
    [DatabaseLines("guide eq \"https://scim.example/v2/guides/start?lang=en#topic\"")]
    [DatabaseLines("guide eq \"https://scim.example/guides/start?lang=en#topic\"")]
    [DatabaseLines("identifier eq \"urn:example:devices:AbC\"")]
    [DatabaseLines("identifier eq \"https://scim.example/Devices/AbC\"")]
    [DatabaseLines("lines[label eq \"strasse\" and amount eq 42]")]
    [DatabaseLines("lines.label eq \"strasse\" and lines.amount eq 42")]
    [DatabaseLines("links.$ref eq \"https://scim.example/v3/Agreements%3ASigned/A\"")]
    [DatabaseLines("not (lines[label eq \"Other\"])")]
    [DatabaseLines("lines pr")]
    public async Task SearchAsync_TypedFilter_SelectsWhatTheFilterEvaluatorSelects(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);

        // Act
        var actual = await lab.FindAsync(TypedLab.Request with { Filter = Parse(filter) });

        // Assert
        var expected = typed
            .Snapshots
            .Where(item => TypedLab
                .Oracle
                .Bind(Parse(filter), ScimSearchCaseValues.TypedLab.Type)(item.Resource))
            .Select(TypedLab.IdOf)
            .Order()
            .ToArray();

        Assert.Equal(
            expected,
            actual
                .Resources
                .Select(item => item.Id)
                .Order()
                .ToArray());

        Assert.Equal(expected.Length, actual.TotalResults);
    }

    [Theory]
    [DatabaseLines("lines eq null")]
    [DatabaseLines("lines ne null")]
    [DatabaseLines("lines[label eq null]")]
    [DatabaseLines("lines[not (label pr)]")]
    public async Task SearchAsync_LineFilterWithHiddenAmounts_SelectsWhatTheEvaluatorSelectsOnTheVisibleViews(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();
        var views = await typed.ReadLimitedViewsAsync();

        // Act
        var page = await lab.FindAsync(
            TypedLab.Request with
            {
                Scope = ScimSearchCaseValues.TypedLab.Limited,
                Filter = Parse(filter),
            });

        // Assert
        var expected = views
            .Where(view => TypedLab
                .Oracle
                .Bind(Parse(filter), ScimSearchCaseValues.TypedLab.Type)(view.Resource))
            .Select(TypedLab.IdOf)
            .Order()
            .ToArray();

        Assert.Equal(
            expected,
            page
                .Resources
                .Select(item => item.Id)
                .Order()
                .ToArray());

        Assert.Equal(expected.Length, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_LineLabelSortWithoutAPage_CountsWithoutReadingValueRows(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();
        lab.Observer.Reads.Clear();

        // Act
        var countOnly = await lab.FindAsync(typed.SortRequest with { Count = 0 });

        // Assert
        Assert.Equal(3, countOnly.TotalResults);
        var countSql = Assert.Single(
            lab.Observer.Reads,
            sql => sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase)
                || sql.Contains("COUNT_BIG(", StringComparison.OrdinalIgnoreCase));

        Assert.DoesNotContain("ScimAttributeValues", countSql, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstPageSortedByLineLabel_OrdersByTheVisibleLabels(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();

        // Act
        var page = await lab.FindAsync(typed.SortRequest);

        // Assert
        Assert.Equal([typed.SortIds[1], typed.SortIds[0]], IdsOf(page));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondPageSortedByLineLabel_ReturnsTheLastEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();
        var first = await lab.FindAsync(typed.SortRequest);

        // Act
        var second = await lab.FindAsync(typed.SortRequest with { After = first.Next });

        // Assert
        Assert.Equal(
            typed.SortIds[2],
            Assert.Single(second.Resources)
                .Id);

        Assert.Equal(3, second.TotalResults);
    }

    [Theory]
    [DatabaseLines(0, "1 0 2")]
    [DatabaseLines(2, "1 2 0")]
    public async Task SearchAsync_VariantHidingTheAmountsOfOneEntry_SortsThatEntryByItsVisibleLines(
        int databaseLevel,
        int efLevel,
        int restricted,
        string order
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();

        // Act
        var mixed = await lab.FindAsync(
            typed.SortRequest with
            {
                Scope = ScimSearchCaseValues.TypedLab.Scope,
                FieldVariants =
                [
                    new ScimSearchFieldVariant(
                        new HashSet<string>(StringComparer.Ordinal) { typed.SortIds[restricted] },
                        _ => true,
                        (_, path) => path != "lines.amount",
                        new string('a', 64)),
                ],
                Count = 3,
            });

        // Assert
        Assert.Equal(SortOrder(typed, order), IdsOf(mixed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PrimaryOfTheSelectedLine_MovesThePrimaryFlagToThatLine(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();

        // Act
        var moved = await typed.SelectZuluAsPrimaryAsync();

        // Assert
        var lines = moved.Resource.GetProperty("lines");
        Assert.True(
            lines[0]
                .GetProperty("Primary")
                .GetBoolean());

        Assert.False(
            lines[1]
                .GetProperty("Primary")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines(true, "0 2 1")]
    [DatabaseLines(false, "2 1 0")]
    public async Task SearchAsync_AfterThePrimaryMoved_SortsByTheLabelsTheReaderMayRead(
        int databaseLevel,
        int efLevel,
        bool limited,
        string order
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();
        await typed.SelectZuluAsPrimaryAsync();
        var scopes = new Dictionary<bool, ScimProvisioningScope>
        {
            [true] = ScimSearchCaseValues.TypedLab.Limited,
            [false] = ScimSearchCaseValues.TypedLab.Scope,
        };

        // Act
        var page = await lab.FindAsync(
            typed.SortRequest with
            {
                Scope = scopes[limited],
                Count = 3,
            });

        // Assert
        Assert.Equal(SortOrder(typed, order), IdsOf(page));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_LabelsSharingALongPrefixAcrossThreePages_ReturnEveryEntryInOrder(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();
        await typed.AddCollisionsAsync();
        var query = CollisionQuery(typed, descending);

        // Act
        var first = await lab.FindAsync(query);
        var middle = await lab.FindAsync(query with { After = first.Next });
        var last = await lab.FindAsync(query with { After = middle.Next });

        // Assert
        Assert.Equal(
            CollisionOrder(typed)[descending],
            first
                .Resources
                .Concat(middle.Resources)
                .Concat(last.Resources)
                .Select(item => item.Id)
                .ToArray());

        Assert.Null(last.Next);
    }

    [Theory]
    [DatabaseLines(false, 1, true)]
    [DatabaseLines(false, 3, false)]
    [DatabaseLines(false, 4, false)]
    [DatabaseLines(false, 5, false)]
    [DatabaseLines(true, 1, true)]
    [DatabaseLines(true, 3, false)]
    [DatabaseLines(true, 4, false)]
    [DatabaseLines(true, 5, false)]
    public async Task SearchAsync_LabelsSharingALongPrefixByOffset_ReturnTheEntriesAtTheOffset(
        int databaseLevel,
        int efLevel,
        bool descending,
        int offset,
        bool hasNext
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();
        await typed.AddCollisionsAsync();

        // Act
        var page = await lab.FindAsync(CollisionQuery(typed, descending) with { StartIndex = offset + 1 });

        // Assert
        Assert.Equal(
            CollisionOrder(typed)[descending]
                .Skip(offset)
                .Take(2)
                .ToArray(),
            IdsOf(page));

        Assert.Equal(hasNext, page.Next is not null);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_BackwardFromTheLastPageOfLongPrefixLabels_ReturnsTheMiddlePage(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var typed = await TypedLab.StartAsync(lab);
        await typed.AddLineEntriesAsync();
        await typed.AddCollisionsAsync();
        var query = CollisionQuery(typed, descending);
        var first = await lab.FindAsync(query);
        var middle = await lab.FindAsync(query with { After = first.Next });
        var last = await lab.FindAsync(query with { After = middle.Next });

        // Act
        var restored = await lab.FindAsync(
            query with
            {
                After = last.Previous,
                Backward = true,
            });

        // Assert
        Assert.Equal(IdsOf(middle), IdsOf(restored));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_LineFilterWithoutReadingLabels_Returns403WithoutAnyRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        _ = await TypedLab.StartAsync(lab);
        lab.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            TypedLab.Request with
            {
                Filter = Parse("lines[label eq \"strasse\"]"),
                CanReadField = (_, path) => path != "lines.label",
            }));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Empty(lab.Observer.Reads);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NonNumericWeight_ReturnsInvalidFilterWithoutAnyRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        _ = await TypedLab.StartAsync(lab);
        lab.Observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            TypedLab.Request with { Filter = Parse("weight eq \"a nonnumeric string\"") }));

        // Assert
        Assert.Equal(
            "invalidFilter",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Empty(lab.Observer.Reads);
    }

    [Theory]
    [DatabaseLines("payload co null")]
    [DatabaseLines("payload sw null")]
    [DatabaseLines("payload ew null")]
    [DatabaseLines("payload eq \"!\"")]
    [DatabaseLines("parts co \"!\"")]
    public async Task SearchAsync_InvalidBinaryLiteralInAnEmptyInventory_ReturnsInvalidFilter(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(TypedLab.Request with { Filter = Parse(filter) }));

        // Assert
        var refused = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, refused.Status);
        Assert.Equal("invalidFilter", refused.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_LinkToACollectionOfAnotherType_ReturnsInvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        _ = await TypedLab.StartAsync(lab);
        var wrongType = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:example:2.0:Entry"],"links":[{"$ref":"Users/wrong"}]}"""u8.ToArray(),
            ScimSearchCaseValues.TypedLab.Type);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.CreateAsync(
            ScimSearchCaseValues.TypedLab.Scope,
            ScimSearchCaseValues.TypedLab.Type,
            wrongType,
            lab.Token));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RelativeTargetUnderAnotherServiceBase_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        _ = await TypedLab.StartAsync(lab);
        var renamed = new ScimProvisioningScope(
            ScimSearchCaseValues.TypedLab.Scope.TenantId,
            ScimSearchCaseValues.TypedLab.Scope.SourceId,
            "client",
            serviceBase: new Uri("https://changed.example/v2/"));

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            TypedLab.Request with
            {
                Scope = renamed,
                Filter = Parse("target eq \"../Devices/AbC\""),
            }));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    private static string[] IdsOf(
        ScimIdentityPage page
    ) => page
        .Resources
        .Select(item => item.Id)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string[] SortOrder(
        TypedLab typed,
        string order
    ) => order
        .Split(' ')
        .Select(index => typed.SortIds[int.Parse(index, CultureInfo.InvariantCulture)])

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static ScimIdentitySearchRequest CollisionQuery(
        TypedLab typed,
        bool descending
    ) => typed.SortRequest with
    {
        AllowedIds = typed.CollisionIds,
        Count = 2,
        IncludeTotal = false,
        Descending = descending,
    };

    /// <summary>
    /// Orders the entries with long shared label prefixes: equal labels by id, the unlabeled entry last.
    /// </summary>
    private static Dictionary<bool, string[]> CollisionOrder(
        TypedLab typed
    )
    {
        var ids = typed.CollisionIds;
        var equal = new[] { ids[1], ids[3] }
            .Order(StringComparer.Ordinal)
            .ToArray();

        return new Dictionary<bool, string[]>
        {
            [false] = [.. equal, ids[2], ids[0], ids[4]],
            [true] = [ids[4], ids[0], ids[2], .. equal],
        };
    }
}
