namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>The field rights and the ranks of the channels refuse the same change of every kind of input.</summary>
public sealed partial class ScimPipelineRuleTests
{
    private const string DisplayUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"externalId":"P-1","userName":"alice",
        "displayName":"Changed"}
        """;

    private const string DisplayRecord = """{"personnelNumber":"P-1","login":"alice","display":"Changed"}""";

    [Fact]
    public async Task Scim_PutOfAFieldTheChannelMayNotWrite_Returns403AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken, notWritable: Name);

        // Act
        var status = await lab.ScimAsync(HttpMethod.Put, "/Users/" + lab.Id, GivenUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutOfAFieldTheChannelMayNotWrite_Returns403AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken, notWritable: Name);

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", GivenRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.Forbidden, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordOfAFieldTheChannelMayNotWrite_ReportsDeniedAndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken, notWritable: Name);

        // Act
        var outcome = await lab.FileAsync(GivenFileRecord, cancellationToken);

        // Assert
        Assert.Equal(ScimSourceSyncOutcome.Denied, outcome);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Scim_PutChangingAFieldOfAHigherRank_Returns403AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var status = await lab.ScimAsync(HttpMethod.Put, "/Users/" + lab.Id, DisplayUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    /// <remarks>REST answers the refusal of a rank with 409 instead of 403 (D-055).</remarks>
    [Fact]
    public async Task Rest_PutChangingAFieldOfAHigherRank_Returns409AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", DisplayRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.Conflict, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordChangingAFieldOfAHigherRank_ReportsDeniedAndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);

        // Act
        var outcome = await lab.FileAsync(DisplayRecord, cancellationToken);

        // Assert
        Assert.Equal(ScimSourceSyncOutcome.Denied, outcome);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    private static bool Name(
        string path
    ) => path == "name";
}
