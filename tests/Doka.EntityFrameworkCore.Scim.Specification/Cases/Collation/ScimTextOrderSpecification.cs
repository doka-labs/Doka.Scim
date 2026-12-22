namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The configured order of case-exact strings: sorting, range filters, the guard against a host of another order and
/// the rebuild of the stored keys.
/// </summary>
public abstract partial class ScimTextOrderSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimTextOrderSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, "externalId")]
    [DatabaseLines(ScimTextOrder.CodePoint, "code")]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, "externalId")]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, "code")]
    public async Task SearchAsync_SortedByACaseExactText_ReturnsTheConfiguredOrder(
        int databaseLevel,
        int efLevel,
        ScimTextOrder order,
        string path
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateLabelsAsync(TestCancellationToken);

        // Act
        var found = await host.FindAsync(Labels(path), TestCancellationToken);

        // Assert
        Assert.Equal(ScimTextOrderValues.Ordered[order], found);
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, "id")]
    [DatabaseLines(ScimTextOrder.CodePoint, "link")]
    [DatabaseLines(ScimTextOrder.CodePoint, "meta.location")]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, "id")]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, "link")]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, "meta.location")]
    public async Task SearchAsync_SortedByAnIdentifierOrReference_ReturnsTheConfiguredOrder(
        int databaseLevel,
        int efLevel,
        ScimTextOrder order,
        string path
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateLabelsAsync(TestCancellationToken);

        // Act
        var found = await host.FindAsync(Labels(path), TestCancellationToken);

        // Assert
        Assert.Equal(
            ScimTextOrderValues.OrderedAscii[order],
            found
                .Where(id => id.Length < 3 && char.IsAscii(id[0]))
                .ToArray());
    }

    [Theory]
    [DatabaseLines("id gt \"B\"", ScimTextOrder.CodePoint, "a,b")]
    [DatabaseLines("externalId gt \"B\"", ScimTextOrder.CodePoint, "a,b")]
    [DatabaseLines("code le \"B\"", ScimTextOrder.CodePoint, "1,12,A,B")]
    [DatabaseLines("link lt \"https://links.example/a\"", ScimTextOrder.CodePoint, "1,12,A,B")]
    [DatabaseLines("meta.location ge \"https://scim.example/scim/v2/Labels/a\"", ScimTextOrder.CodePoint, "a,b")]
    [DatabaseLines("id gt \"B\"", ScimTextOrder.UnicodeCollation, "")]
    [DatabaseLines("externalId lt \"b\"", ScimTextOrder.UnicodeCollation, "1,12,A,a")]
    [DatabaseLines("code le \"a\"", ScimTextOrder.UnicodeCollation, "1,12,a")]
    [DatabaseLines("link lt \"https://links.example/a\"", ScimTextOrder.UnicodeCollation, "1,12")]
    [DatabaseLines(
        "meta.location ge \"https://scim.example/scim/v2/Labels/b\"",
        ScimTextOrder.UnicodeCollation,
        "B,b")]
    public async Task SearchAsync_RangeFilterOnACaseExactValue_FollowsTheConfiguredOrder(
        int databaseLevel,
        int efLevel,
        string filter,
        ScimTextOrder order,
        string expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateLabelsAsync(TestCancellationToken);

        // Act
        var found = await host.FindAsync(Labels(null, filter), TestCancellationToken);

        // Assert
        Assert.Equal(
            expected,
            string.Join(
                ',',
                found
                    .Where(id => id.Length < 3 && char.IsAscii(id[0]))
                    .Order(StringComparer.Ordinal)));
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation)]
    public async Task SearchAsync_RangeFilterOnATextThatIgnoresCase_FollowsTheCollationInEitherOrder(
        int databaseLevel,
        int efLevel,
        ScimTextOrder order
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateLabelsAsync(TestCancellationToken);

        // Act
        var found = await host.FindAsync(
            Labels(null, "note ge \"A\" and note lt \"B\""),
            TestCancellationToken);

        // Assert
        Assert.Equal(["A", "a"], found.Order(StringComparer.Ordinal));
    }

    [Theory]
    [DatabaseLines("members.value eq \"Badge-1\"", ScimTextOrder.CodePoint, "of-Badge")]
    [DatabaseLines("members.value eq \"badge-1\"", ScimTextOrder.CodePoint, "of-badge")]
    [DatabaseLines("members.value lt \"a\"", ScimTextOrder.CodePoint, "of-Badge")]
    [DatabaseLines("members.value lt \"Badge-1\"", ScimTextOrder.UnicodeCollation, "of-badge")]
    [DatabaseLines("members.type lt \"a\"", ScimTextOrder.CodePoint, "of-Badge")]
    [DatabaseLines("members.type lt \"Badge\"", ScimTextOrder.UnicodeCollation, "of-badge")]
    [DatabaseLines(
        "members.$ref lt \"https://scim.example/scim/v2/StaffBadges/a\"",
        ScimTextOrder.CodePoint,
        "of-Badge,of-badge")]
    public async Task SearchAsync_FilterOnACaseExactMemberValue_FollowsTheConfiguredOrder(
        int databaseLevel,
        int efLevel,
        string filter,
        ScimTextOrder order,
        string expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateGroupsAsync(TestCancellationToken);

        // Act
        var found = await host.FindAsync(
            Request(ScimTextOrderValues.Group, null, filter),
            TestCancellationToken);

        // Assert
        Assert.Equal(expected, string.Join(',', found.Order(StringComparer.Ordinal)));
    }

    [Theory]
    [DatabaseLines("members.value", ScimTextOrder.CodePoint, "of-Badge,of-badge")]
    [DatabaseLines("members.value", ScimTextOrder.UnicodeCollation, "of-badge,of-Badge")]
    [DatabaseLines("members.$ref", ScimTextOrder.CodePoint, "of-badge,of-Badge")]
    public async Task SearchAsync_GroupsSortedByACaseExactMemberValue_ReturnsTheConfiguredOrder(
        int databaseLevel,
        int efLevel,
        string path,
        ScimTextOrder order,
        string expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateGroupsAsync(TestCancellationToken);

        // Act
        var found = await host.FindAsync(Request(ScimTextOrderValues.Group, path, null), TestCancellationToken);

        // Assert
        Assert.Equal(expected, string.Join(',', found));
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation)]
    public async Task SearchAsync_PagedByCursorInEitherOrder_ReturnsEveryResourceOnce(
        int databaseLevel,
        int efLevel,
        ScimTextOrder order
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateLabelsAsync(TestCancellationToken);
        List<string> codes = [];
        ScimSearchPosition? after = null;

        // Act
        do
        {
            var page = await host.SearchAsync(
                Labels("externalId") with
                {
                    Count = 3,
                    After = after,
                },
                TestCancellationToken);

            codes.AddRange(page.Resources.Select(resource => resource.ExternalId ?? string.Empty));
            after = page.Next;
        }
        while (after is not null
            && codes.Count <= ScimTextOrderValues.Codes.Length);

        // Assert
        Assert.Equal(ScimTextOrderValues.Ordered[order], codes);
    }

    [Theory]
    [DatabaseLines("members[value gt \"a\"]", ScimTextOrder.CodePoint)]
    [DatabaseLines("members[value lt \"Badge-1\"]", ScimTextOrder.UnicodeCollation)]
    public async Task PatchAsync_RangeSelectorOnACaseExactMemberValue_RemovesByTheConfiguredOrder(
        int databaseLevel,
        int efLevel,
        string path,
        ScimTextOrder order
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateGroupsAsync(TestCancellationToken);
        await host.PatchGroupAsync(
            new
            {
                op = "add",
                path = "members",
                value = new[]
                {
                    new
                    {
                        value = "badge-1",
                        type = "badge",
                    },
                },
            },
            TestCancellationToken);

        // Act
        var changed = await host.PatchGroupAsync(
            new
            {
                op = "remove",
                path,
            },
            TestCancellationToken);

        // Assert
        var member = Assert.Single(
            changed
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            "Badge-1",
            member
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines("groups.value eq \"of-Badge\"", ScimTextOrder.CodePoint)]
    [DatabaseLines("groups.value lt \"of-a\"", ScimTextOrder.CodePoint)]
    [DatabaseLines("groups.value gt \"of-badge\"", ScimTextOrder.UnicodeCollation)]
    public async Task SearchAsync_FilterOnACaseExactGroupValue_FollowsTheConfiguredOrder(
        int databaseLevel,
        int efLevel,
        string filter,
        ScimTextOrder order
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        await host.CreateGroupsAsync(TestCancellationToken);

        // Act
        var found = await host.FindAsync(
            Request(ScimMembershipValues.MemberTypeLab.Upper, null, filter),
            TestCancellationToken);

        // Assert
        Assert.Equal(["Badge-1"], found);
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation)]
    public async Task SearchAsync_CursorAfterAnEmptyText_ContinuesWithTheNextResource(
        int databaseLevel,
        int efLevel,
        ScimTextOrder order
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);
        var filled = await host.CreateRepeatedlyAsync("a", TestCancellationToken);
        var empty = await host.CreateRepeatedlyAsync(string.Empty, TestCancellationToken);
        var first = await host.SearchAsync(Labels("code") with { Count = 1 }, TestCancellationToken);

        // Act
        var second = await host.SearchAsync(
            Labels("code") with
            {
                Count = 1,
                After = first.Next,
            },
            TestCancellationToken);

        // Assert
        Assert.Equal(
            empty
                .Resource
                .GetProperty("id")
                .GetString(),
            Assert.Single(first.Resources).Id);

        Assert.Equal(
            filled
                .Resource
                .GetProperty("id")
                .GetString(),
            Assert.Single(second.Resources).Id);
    }

    private static ScimIdentitySearchRequest Labels(
        string? sort,
        string? filter = null
    ) => Request(ScimTextOrderValues.Label, sort, filter);

    private static ScimIdentitySearchRequest Request(
        ScimResourceTypeDefinition type,
        string? sort,
        string? filter
    )
    {
        ScimFilter? parsed = null;
        if (filter is not null
            && !ScimFilterParser.TryParse(filter, out parsed, out _))
        {
            throw new InvalidOperationException("The filter does not parse.");
        }

        return new ScimIdentitySearchRequest(
            ScimTextOrderValues.Scope,
            type,
            parsed,
            sort,
            false,
            1,
            20,
            true,
            null,
            (_, _) => true,
            null);
    }
}
