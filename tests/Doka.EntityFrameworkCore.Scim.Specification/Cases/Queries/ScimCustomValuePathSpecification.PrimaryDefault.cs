namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomValuePathSpecification<TServer>
{
    [Theory]
    [DatabaseLines("jobs[primary eq false]")]
    [DatabaseLines("jobs.primary eq false")]
    [DatabaseLines("jobs[primary ne true]")]
    [DatabaseLines("jobs[not (primary eq true)]")]
    public async Task SearchAsync_PrimaryFalseFilter_MatchesEveryJobWithoutTheFlag(
        int databaseLevel,
        int efLevel,
        string expression
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();
        await lab.ArrangePrimaryOnlyAsync();

        // Act
        var page = await lab.FindAsync(ScimCustomValuePathValues.Current, expression, 10);

        // Assert
        Assert.Equal(
            lab.IdsOf("matched split private-only visible-second"),
            page
                .Resources
                .Select(resource => resource.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines("jobs[primary ne false]")]
    [DatabaseLines("jobs.primary eq true")]
    public async Task SearchAsync_PrimaryNotFalseFilter_MatchesOnlyTheFlaggedJobs(
        int databaseLevel,
        int efLevel,
        string expression
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await JobsLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReorderedAsync();
        await lab.ArrangePrimaryOnlyAsync();

        // Act
        var page = await lab.FindAsync(ScimCustomValuePathValues.Current, expression, 10);

        // Assert
        Assert.Equal(
            lab.IdsOf("primary-only visible-second"),
            page
                .Resources
                .Select(resource => resource.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }
}
