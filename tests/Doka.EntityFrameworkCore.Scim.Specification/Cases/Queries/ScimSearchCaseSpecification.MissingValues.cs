namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    // WHY: The page size moves the border between the users with and without a value inside and between pages.
    [Theory]
    [DatabaseLines("externalId", false, 1)]
    [DatabaseLines("externalId", false, 2)]
    [DatabaseLines("externalId", true, 1)]
    [DatabaseLines("externalId", true, 2)]
    [DatabaseLines("displayName", false, 1)]
    [DatabaseLines("displayName", false, 2)]
    [DatabaseLines("displayName", true, 1)]
    [DatabaseLines("displayName", true, 2)]
    public async Task SearchAsync_PagesByAValueSomeUsersLack_ReturnEachUserOnceInOrder(
        int databaseLevel,
        int efLevel,
        string sortBy,
        bool descending,
        int count
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var expected = await AddUsersWithoutValuesAsync(lab, sortBy, descending);
        var request = Live() with
        {
            SortBy = sortBy,
            Descending = descending,
            Count = count,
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
            && visited.Count <= expected.Count);

        // Assert
        Assert.Equal(expected, visited);
    }

    [Theory]
    [DatabaseLines("externalId", false, 1)]
    [DatabaseLines("externalId", false, 2)]
    [DatabaseLines("externalId", true, 1)]
    [DatabaseLines("externalId", true, 2)]
    [DatabaseLines("displayName", false, 1)]
    [DatabaseLines("displayName", false, 2)]
    [DatabaseLines("displayName", true, 1)]
    [DatabaseLines("displayName", true, 2)]
    public async Task SearchAsync_PagesBackwardByAValueSomeUsersLack_ReturnTheEarlierUsers(
        int databaseLevel,
        int efLevel,
        string sortBy,
        bool descending,
        int count
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var expected = await AddUsersWithoutValuesAsync(lab, sortBy, descending);
        var request = Live() with
        {
            SortBy = sortBy,
            Descending = descending,
            Count = count,
        };

        var last = await lab.FindAsync(request with { StartIndex = expected.Count });
        var before = last.Previous;
        List<string> visited = [];

        // Act
        while (before is not null
            && visited.Count <= expected.Count)
        {
            var page = await lab.FindAsync(
                request with
                {
                    After = before,
                    Backward = true,
                });

            visited.InsertRange(0, page.Resources.Select(row => row.Id));
            before = page.Previous;
        }

        // Assert
        Assert.Equal(expected.SkipLast(1), visited);
    }

    /// <summary>Adds two users without the sorted value and returns all user ids in the requested order.</summary>
    private static async Task<List<string>> AddUsersWithoutValuesAsync(
        SearchLab lab,
        string sortBy,
        bool descending
    )
    {
        var users = new List<string> { lab.Id("dan") };
        foreach (var name in new[] { "erin", "frank" })
        {
            var user = await lab.Store.CreateUserAsync(
                ScimSearchCaseValues.SearchLab.Scope,
                new ScimUserCreate(name),
                lab.Token);

            users.Add(user.Id);
        }

        lab.Db.ChangeTracker.Clear();
        users.Sort(StringComparer.Ordinal);
        var present = lab.Ids(
            sortBy == "externalId"
                ? "alice bob carol"
                : "bob carol alice");

        if (descending)
        {
            users.AddRange(present.Reverse());
        }
        else
        {
            users.InsertRange(0, present);
        }

        return users;
    }
}
