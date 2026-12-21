using Doka.AspNetCore.Scim.Tests.Rest;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>
///     Each rule of the SCIM pipeline refuses the same write of a SCIM, a REST and a file channel under one
///     configuration, every channel in its own answer format, and the stored user stays unchanged (D-057).
/// </summary>
/// <remarks>
///     A write that sets the given name touches no field of a higher rank, so only the rule under test can refuse it.
/// </remarks>
public sealed partial class ScimPipelineRuleTests
{
    private const string GivenUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"externalId":"P-1","userName":"alice",
        "displayName":"Alice","name":{"givenName":"Changed"}}
        """;

    private const string GivenRecord = """
        {"personnelNumber":"P-1","login":"alice","display":"Alice","name":{"first":"Changed"}}
        """;

    private const string GivenFileRecord = """
        {"personnelNumber":"P-1","login":"alice","display":"Alice","first":"Changed"}
        """;

    private const string NewRecord = """{"personnelNumber":"P-2","login":"bob"}""";

    private const ScimChannelOperations WithoutReplace = ScimTestChannels.All & ~ScimChannelOperations.Replace;

    [Fact]
    public async Task Scim_PutWhereTheChannelMayNotReplace_Returns403AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken, WithoutReplace);

        // Act
        var status = await lab.ScimAsync(HttpMethod.Put, "/Users/" + lab.Id, GivenUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutWhereTheChannelMayNotReplace_Returns403AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken, WithoutReplace);

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", GivenRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.Forbidden, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordWhereTheChannelMayNotReplace_ReportsDeniedAndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken, WithoutReplace);

        // Act
        var outcome = await lab.FileAsync(GivenFileRecord, cancellationToken);

        // Assert
        Assert.Equal(ScimSourceSyncOutcome.Denied, outcome);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Scim_PostWithoutReadOnTheIdOfTheCreation_Returns404AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        DenyTheIdOfACreation(lab);

        // Act
        var status = await lab.ScimAsync(
            HttpMethod.Post,
            "/Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"externalId":"P-2","userName":"bob"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, status);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutOfANewKeyWithoutReadOnTheIdOfTheCreation_Returns404AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        DenyTheIdOfACreation(lab);

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-2", NewRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.NotFound, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    /// <remarks>The file run has no HTTP context; the creation still passes the identity check of SCIM.</remarks>
    [Fact]
    public async Task File_RecordOfANewKeyWithoutReadOnTheIdOfTheCreation_ReportsMissingTargetAndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        DenyTheIdOfACreation(lab);

        // Act
        var outcome = await lab.FileAsync(NewRecord, cancellationToken);

        // Assert
        Assert.Equal(ScimSourceSyncOutcome.MissingTarget, outcome);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    /// <summary>
    ///     Grants reading the id to every operation but a creation, so the key searches of REST and the file run still
    ///     find no user and only the creation meets the identity check.
    /// </summary>
    private static void DenyTheIdOfACreation(
        ScimPipelineLab lab
    ) => lab.Policy.BeforeResolve = (operation, _) =>
    {
        lab.Policy.CanReadField = operation == ScimProvisioningOperation.Create
            ? WithoutId
            : (_, _) => true;

        return Task.CompletedTask;
    };

    private static bool WithoutId(
        string schema,
        string path
    ) => path != ScimAttributeNames.Id;

    private static void AssertProblem(
        HttpStatusCode expected,
        ScimRestAnswer answer
    )
    {
        Assert.Equal(expected, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
    }

    private static async Task AssertUnchangedAsync(
        ScimPipelineLab lab,
        CancellationToken cancellationToken
    ) => Assert.Equal(("Alice", (string?)null, 1), await lab.StoredAsync(cancellationToken));
}
