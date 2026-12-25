namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines("meta.created", false)]
    [DatabaseLines("meta.created", true)]
    [DatabaseLines("meta.lastModified", false)]
    [DatabaseLines("meta.lastModified", true)]
    public async Task SearchAsync_PagesByMetadataTimeWithEqualTimes_ReturnEachUserOnceInOrder(
        int databaseLevel,
        int efLevel,
        string sortBy,
        bool descending
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var expected = await SetTimesAsync(lab, descending);
        var request = Live() with
        {
            SortBy = sortBy,
            Descending = descending,
        };

        List<string> visited = [];
        ScimSearchPosition? after = null;

        // Act
        do
        {
            var page = await lab.FindAsync(request with { After = after });
            visited.AddRange(page.Resources.Select(row => row.Id));
            after = page.Next;
        } while (after is not null
            && visited.Count <= expected.Length);

        // Assert
        Assert.Equal(expected, visited);
    }

    [Theory]
    [DatabaseLines("meta.created", false)]
    [DatabaseLines("meta.created", true)]
    [DatabaseLines("meta.lastModified", false)]
    [DatabaseLines("meta.lastModified", true)]
    public async Task SearchAsync_PagesBackwardByMetadataTimeWithEqualTimes_ReturnTheEarlierUsersInReverse(
        int databaseLevel,
        int efLevel,
        string sortBy,
        bool descending
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var expected = await SetTimesAsync(lab, descending);
        var request = Live() with
        {
            SortBy = sortBy,
            Descending = descending,
        };

        var last = await lab.FindAsync(request with { StartIndex = expected.Length });
        var before = last.Previous;
        List<string> visited = [];

        // Act
        while (before is not null
            && visited.Count <= expected.Length)
        {
            var page = await lab.FindAsync(
                request with
                {
                    After = before,
                    Backward = true,
                });

            visited.AddRange(page.Resources.Select(row => row.Id));
            before = page.Previous;
        }

        // Assert
        Assert.Equal(
            expected
                .Reverse()
                .Skip(1),
            visited);
    }

    /// <summary>Gives two of the four users the same times and returns the ids in the requested order.</summary>
    private static async Task<string[]> SetTimesAsync(
        SearchLab lab,
        bool descending
    )
    {
        var hours = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["alice"] = 3,
            ["bob"] = 2,
            ["carol"] = 2,
            ["dan"] = 1,
        };

        var start = new DateTime(
            2026,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        foreach (var (user, hour) in hours)
        {
            var id = lab.Id(user);
            var ticks = start.AddHours(hour)
                .Ticks;

            await lab
                .Db
                .Set<ScimResourceRecord>()
                .Where(row => row.Id == id)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.CreatedUtcTicks, ticks)
                        .SetProperty(row => row.ModifiedUtcTicks, ticks),
                    lab.Token);
        }

        var ordered = descending
            ? hours.OrderByDescending(entry => entry.Value)
            : hours.OrderBy(entry => entry.Value);

        return ordered
            .ThenBy(entry => lab.Id(entry.Key), StringComparer.Ordinal)
            .Select(entry => lab.Id(entry.Key))
            .ToArray();
    }
}
