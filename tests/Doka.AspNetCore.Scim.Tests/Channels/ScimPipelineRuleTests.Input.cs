namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>The resource validation and the preconditions refuse the same write of every kind of input.</summary>
public sealed partial class ScimPipelineRuleTests
{
    private const string StaleTag = "W/\"stale\"";

    [Fact]
    public async Task Scim_PutOfAGivenNameThatIsNoText_Returns400AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var status = await lab.ScimAsync(
            HttpMethod.Put,
            "/Users/" + lab.Id,
            GivenUser.Replace("\"Changed\"", "7", StringComparison.Ordinal),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutOfAGivenNameThatIsNoText_Returns422AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var answer = await lab.RestAsync(
            HttpMethod.Put,
            "/users/P-1",
            GivenRecord.Replace("\"Changed\"", "7", StringComparison.Ordinal),
            cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.UnprocessableEntity, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordOfAGivenNameThatIsNoText_ReportsInvalidRowAndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var outcome = await lab.FileAsync(
            GivenFileRecord.Replace("\"Changed\"", "7", StringComparison.Ordinal),
            cancellationToken);

        // Assert
        Assert.Equal(ScimSourceSyncOutcome.InvalidRow, outcome);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Scim_PutWithAStaleIfMatch_Returns412AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var status = await lab.ScimAsync(HttpMethod.Put, "/Users/" + lab.Id, GivenUser, cancellationToken, StaleTag);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, status);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutWithAStaleIfMatch_Returns412AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", GivenRecord, cancellationToken, StaleTag);

        // Assert
        AssertProblem(HttpStatusCode.PreconditionFailed, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }
}
