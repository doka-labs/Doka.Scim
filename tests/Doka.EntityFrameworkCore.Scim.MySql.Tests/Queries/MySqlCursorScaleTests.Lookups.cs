namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Queries;

/// <summary>
/// Looks one user up by its exact identifiers and pages by the metadata times, and checks on MariaDB how many rows
/// each statement examines in an inventory of 20,000 users.
/// </summary>
public sealed partial class MySqlCursorScaleTests
{
    [Theory]
    [InlineData("uuid", "id")]
    [InlineData("opaque", "id")]
    [InlineData("deep", "id")]
    [InlineData("uuid", "externalId")]
    [InlineData("opaque", "externalId")]
    [InlineData("uuid", "displayName")]
    [InlineData("opaque", "displayName")]
    public async Task SearchAsync_ExactIdentifier_ExaminesOnlyTheMatchingRow(
        string shape,
        string attribute
    )
    {
        // Arrange
        Assert.SkipUnless(
            MySqlServer.IsMariaDb,
            "The plan evidence needs ANALYZE FORMAT=JSON, which only MariaDB has.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync(shape, cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var (id, external, display) =
            await session.ReadIdentifiersAsync(inventory.Sorted[12_345].Id, cancellationToken);

        var value = attribute switch
        {
            "id" => id,
            "externalId" => external,
            _ => display,
        };

        var request = session.Baseline with
        {
            IncludeTotal = true,
            Filter = ExactFilter(attribute, value),
        };

        session.Capture.Start();

        // Act
        var page = await session.Service.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Equal(
            id,
            Assert.Single(page.Resources)
                .Id);

        var accesses = await session.Capture.ReadAccessAsync(session.Analysis, cancellationToken);
        Assert.NotEmpty(accesses);
        Assert.All(
            accesses,
            access => Assert.True(
                access.Rows is >= 0 and <= 5,
                $"{access.Rows} rows of {access.Table} were examined through {access.Index ?? "no index"}."));
    }

    [Theory]
    [InlineData("id", false, 2_001)]
    [InlineData("id", false, 18_001)]
    [InlineData("id", true, 2_001)]
    [InlineData("id", true, 18_001)]
    [InlineData("meta.created", false, 2_001)]
    [InlineData("meta.created", false, 18_001)]
    [InlineData("meta.created", true, 2_001)]
    [InlineData("meta.created", true, 18_001)]
    [InlineData("meta.lastModified", false, 2_001)]
    [InlineData("meta.lastModified", false, 18_001)]
    [InlineData("meta.lastModified", true, 2_001)]
    [InlineData("meta.lastModified", true, 18_001)]
    [InlineData("externalId", false, 2_001)]
    [InlineData("externalId", false, 18_001)]
    [InlineData("externalId", true, 2_001)]
    [InlineData("externalId", true, 18_001)]
    public async Task SearchAsync_DeepPageSortedByAnIndexedKey_ExaminesOnlyThePage(
        string sortBy,
        bool descending,
        int startIndex
    )
    {
        // Arrange
        Assert.SkipUnless(
            MySqlServer.IsMariaDb,
            "The plan evidence needs ANALYZE FORMAT=JSON, which only MariaDB has.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await _inventories.GetAsync("uuid", cancellationToken);
        await using var session = await inventory.OpenAsync(cancellationToken);
        var request = session.Baseline with
        {
            SortBy = sortBy,
            Descending = descending,
        };

        var skipped = await session.Service.SearchAsync(
            request with
            {
                StartIndex = startIndex,
                Count = 1,
            },
            cancellationToken);

        session.Capture.Start();

        // Act
        var page = await session.Service.SearchAsync(request with { After = skipped.Next }, cancellationToken);

        // Assert
        Assert.Equal(100, page.Resources.Count);
        var accesses = await session.Capture.ReadAccessAsync(session.Analysis, cancellationToken);
        Assert.NotEmpty(accesses);
        Assert.All(
            accesses,
            access => Assert.True(
                access.Rows is >= 0 and <= 500,
                $"{access.Rows} rows of {access.Table} were examined through {access.Index ?? "no index"}."));
    }

    private static ScimFilter ExactFilter(
        string attribute,
        string? value
    ) => ScimFilterParser.TryParse($"{attribute} eq {JsonSerializer.Serialize(value)}", out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The identifier filter does not parse.");
}
