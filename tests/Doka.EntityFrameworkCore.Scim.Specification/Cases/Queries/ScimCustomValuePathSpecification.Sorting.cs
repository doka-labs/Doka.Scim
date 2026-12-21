namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomValuePathSpecification<TServer>
{
    private const string MissingLevel = "jobs[team eq \"Support\" and level eq null]";
    private const string AssignedLevel = "jobs[team eq \"Support\" and level pr]";

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_PrimaryFlagFilter_FindsTheReorderedUserWithItsPrimaryJobFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();

        // Act
        var page = await lab.FindAsync(ScimCustomValuePathValues.Current, "jobs[primary eq true]", 1);

        // Assert
        Assert.Equal(
            lab.Ids["visible-second"],
            Assert.Single(page.Resources)
                .Id);

        var jobs = JobsLab.Jobs(
            Assert.Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource);

        Assert.True(
            jobs[0]
                .GetProperty("primary")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByJobTeam_ReturnsTheReorderedUserFirstOfTwo(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();

        // Act
        var first = await lab.Search.SearchAsync(lab.Sort, cancellationToken);

        // Assert
        Assert.Equal(2, first.TotalResults);
        Assert.Equal(
            lab.Ids["visible-second"],
            Assert.Single(first.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByJobTeam_ReturnsTheJobsOfADirectRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();

        // Act
        var first = await lab.Search.SearchAsync(lab.Sort, cancellationToken);

        // Assert
        var direct = await lab.Store.GetAsync(
            ScimCustomValuePathValues.JobsLab.SortingScope,
            ScimCustomValuePathValues.JobsLab.Type,
            lab.Ids["visible-second"],
            cancellationToken);

        Assert.NotNull(direct);
        var searched = JobsLab.Jobs(
            Assert.Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(first.Snapshots, exactMatch: false))
                .Resource);

        Assert.True(JsonElement.DeepEquals(JobsLab.Jobs(direct.Resource), searched));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByJobTeam_HidesTheJobVisibleOnlyThroughItsInternalCode(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();

        // Act
        var first = await lab.Search.SearchAsync(lab.Sort, cancellationToken);

        // Assert
        var visibleJob = Assert.Single(
            JobsLab
                .Jobs(
                    Assert.Single(
                            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(first.Snapshots, exactMatch: false))
                        .Resource)
                .EnumerateArray());

        Assert.Equal(
            "Alpha",
            visibleJob
                .GetProperty("team")
                .GetString());

        Assert.False(visibleJob.TryGetProperty("internalCode", out _));
        Assert.True(
            visibleJob
                .GetProperty("primary")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByJobTeamWithTwoRows_ReturnsEachUserWithOnlyItsReadableJob(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();

        // Act
        var paired = await lab.Search.SearchAsync(lab.Sort with { Count = 2 }, cancellationToken);

        // Assert
        Assert.Collection(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(paired.Snapshots, exactMatch: false),
            snapshot => AssertSingleJob(snapshot.Resource, lab.Ids["visible-second"], "Alpha"),
            snapshot => AssertSingleJob(snapshot.Resource, lab.Ids["matched"], "Core"));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondPageSortedByJobTeam_ReturnsTheMatchedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();
        var first = await lab.Search.SearchAsync(lab.Sort, cancellationToken);

        // Act
        var second = await lab.Search.SearchAsync(lab.Sort with { After = first.Next }, cancellationToken);

        // Assert
        Assert.Equal(
            lab.Ids["matched"],
            Assert.Single(second.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_BackwardFromTheSecondPageByJobTeam_ReturnsTheReorderedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();
        var first = await lab.Search.SearchAsync(lab.Sort, cancellationToken);
        var second = await lab.Search.SearchAsync(lab.Sort with { After = first.Next }, cancellationToken);

        // Act
        var previous = await lab.Search.SearchAsync(
            lab.Sort with
            {
                After = second.Previous,
                Backward = true,
            },
            cancellationToken);

        // Assert
        Assert.Equal(
            lab.Ids["visible-second"],
            Assert.Single(previous.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByJobTeamFromTheSecondIndex_ReturnsTheMatchedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();

        // Act
        var offset = await lab.Search.SearchAsync(lab.Sort with { StartIndex = 2 }, cancellationToken);

        // Assert
        Assert.Equal(
            lab.Ids["matched"],
            Assert.Single(offset.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("internalCode", 0)]
    [DatabaseLines("internalCode", 1)]
    [DatabaseLines("primary", 0)]
    [DatabaseLines("primary", 1)]
    public async Task SearchAsync_SortedByAnUnreadableJobField_Returns403(
        int databaseLevel,
        int efLevel,
        string field,
        int size
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();

        // Act
        var error = await Record.ExceptionAsync(() => lab.Search.SearchAsync(
            lab.Sort with
            {
                Scope = ScimCustomValuePathValues.JobsLab.RestrictedScope,
                SortBy = SchemaId + ":jobs." + field,
                Count = size,
            },
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SupportJobWithoutALevel_FindsOnlyTheUserWithSuchAJob(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeSupportAsync();

        // Act
        var missing = await lab.FindAsync(ScimCustomValuePathValues.Restricted, MissingLevel, 10);

        // Assert
        Assert.Equal(1, missing.TotalResults);
        Assert.Equal(
            lab.Ids["support"],
            Assert.Single(missing.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("jobs[team eq \"Support\" and level ne null]")]
    [DatabaseLines(AssignedLevel)]
    public async Task SearchAsync_SupportJobWithALevel_CountsBothSupportUsers(
        int databaseLevel,
        int efLevel,
        string expression
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeSupportAsync();

        // Act
        var page = await lab.FindAsync(ScimCustomValuePathValues.Restricted, expression, 0);

        // Assert
        Assert.Equal(2, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_TeamOfTheSupportJobsWithALevel_RenamesOnlyThoseJobs(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeSupportAsync();

        // Act
        await lab.PatchAsync(AssignedLevel + ".team", "replace", "Confirmed");

        // Assert
        Assert.Equal(1, (await lab.FindAsync(ScimCustomValuePathValues.Restricted, AssignedLevel, 0)).TotalResults);
        var page = await lab.FindAsync(
            ScimCustomValuePathValues.Restricted,
            "jobs[team eq \"Confirmed\" and level eq 0]",
            10);

        var confirmed = Assert.Single(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false));

        Assert.Equal(
            lab.Ids["support"],
            confirmed
                .Resource
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            ["Support", "Confirmed", "Other", "Support"],
            JobsLab
                .Jobs(confirmed.Resource)
                .EnumerateArray()
                .Select(job => job
                    .GetProperty("team")
                    .GetString())
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LevelOfTheSupportJobsWithoutALevel_SetsOnlyThoseLevels(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeSupportAsync();
        await lab.PatchAsync(AssignedLevel + ".team", "replace", "Confirmed");

        // Act
        await lab.PatchAsync(MissingLevel + ".level", "add", 5);

        // Assert
        lab.Db.ChangeTracker.Clear();
        var updated = await lab.Store.GetAsync(
            ScimCustomValuePathValues.JobsLab.RestrictedScope,
            ScimCustomValuePathValues.JobsLab.Type,
            lab.Ids["support"],
            cancellationToken);

        Assert.NotNull(updated);
        Assert.Equal(
            [5, 0, null, 5],
            JobsLab
                .Jobs(updated.Resource)
                .EnumerateArray()
                .Select(job => job.TryGetProperty("level", out var level)
                    ? level.GetInt32()
                    : (int?)null)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_AfterTheLevelPatch_FindsTheSupportUserByItsNewLevel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeSupportAsync();
        await lab.PatchAsync(AssignedLevel + ".team", "replace", "Confirmed");
        await lab.PatchAsync(MissingLevel + ".level", "add", 5);

        // Act
        var page = await lab.FindAsync(
            ScimCustomValuePathValues.Restricted,
            "jobs[team eq \"Support\" and level eq 5]",
            10);

        // Assert
        Assert.Equal(
            lab.Ids["support"],
            Assert.Single(page.Resources)
                .Id);

        Assert.Equal(0, (await lab.FindAsync(ScimCustomValuePathValues.Restricted, MissingLevel, 0)).TotalResults);
    }

    private static void AssertSingleJob(
        JsonElement resource,
        string id,
        string team
    )
    {
        Assert.Equal(
            id,
            resource
                .GetProperty("id")
                .GetString());

        var job = Assert.Single(
            JobsLab
                .Jobs(resource)
                .EnumerateArray());

        Assert.Equal(
            team,
            job
                .GetProperty("team")
                .GetString());

        Assert.False(job.TryGetProperty("internalCode", out _));
    }
}
