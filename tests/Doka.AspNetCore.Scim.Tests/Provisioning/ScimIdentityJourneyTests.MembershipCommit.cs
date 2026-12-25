namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string CommitActor = "cache";

    private const string TitlePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"title",
        "value":"updated"}]}
        """;

    private ScimCommitConflict? _commitFault;

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task PatchUser_CommitUnconfirmed_Returns503ScimError(
        bool afterCommit,
        bool bindRetry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, created) = await CreateCommitUserAsync(cancellationToken);
        BindRetry(bindRetry);
        _commitFault = new ScimCommitConflict(afterCommit);

        // Act
        using var failed = await SendConditionalAsync(
            HttpMethod.Patch,
            path,
            CommitActor,
            TitlePatch,
            created,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        using var error = await ReadAsync(failed, cancellationToken);
        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task PatchUser_CommitUnconfirmed_AuditsATechnicalFailureWithUnknownEffect(
        bool afterCommit,
        bool bindRetry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, created) = await CreateCommitUserAsync(cancellationToken);
        BindRetry(bindRetry);
        _commitFault = new ScimCommitConflict(afterCommit);

        // Act
        using var failed = await SendConditionalAsync(
            HttpMethod.Patch,
            path,
            CommitActor,
            TitlePatch,
            created,
            null,
            cancellationToken);

        // Assert
        var observation = await ReadAuditAsync(cancellationToken);
        Assert.Equal("TechnicalFailure", observation.Outcome);
        Assert.Equal(503, observation.HttpStatus);
        Assert.Null(observation.ResourceEffect);
    }

    [Theory]
    [InlineData(true, true, "updated", 2)]
    [InlineData(false, true, "initial", 1)]
    [InlineData(true, false, "updated", 2)]
    [InlineData(false, false, "initial", 1)]
    public async Task GetUser_AfterAnUnconfirmedCommit_ShowsWhetherThePatchLanded(
        bool afterCommit,
        bool bindRetry,
        string title,
        int journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, created) = await StartUnconfirmedPatchAsync(afterCommit, bindRetry, cancellationToken);

        // Act
        using var read = await SendAsync(HttpMethod.Get, path, CommitActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var current = await ReadAsync(read, cancellationToken);
        Assert.Null((await ReadAuditAsync(cancellationToken)).ResourceEffect);
        Assert.Equal(
            title,
            current
                .RootElement
                .GetProperty("title")
                .GetString());

        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(!afterCommit, created.Equals(read.Headers.ETag));
        Assert.Equal(journal, await CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [InlineData(true, true, "NoChange")]
    [InlineData(false, true, "Committed")]
    [InlineData(false, false, "Committed")]
    public async Task RetryPatch_AfterAnUnconfirmedCommit_AppliesTheTitleOnce(
        bool afterCommit,
        bool bindRetry,
        string effect
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, created) = await StartUnconfirmedPatchAsync(afterCommit, bindRetry, cancellationToken);

        // Act
        using var retry = await SendConditionalAsync(
            HttpMethod.Patch,
            path,
            CommitActor,
            TitlePatch,
            created,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        using var retried = await ReadAsync(retry, cancellationToken);
        var retryAudit = await ReadAuditAsync(cancellationToken);
        Assert.Equal((int)retry.StatusCode, retryAudit.HttpStatus);
        Assert.Equal(effect, retryAudit.ResourceEffect);
        Assert.Equal(
            "updated",
            retried
                .RootElement
                .GetProperty("title")
                .GetString());

        Assert.Equal(2, await CountJournalEntriesAsync(cancellationToken));
    }

    [Fact]
    public async Task RetryPatch_AfterAnUnconfirmedCommitWithoutABoundRetry_RefusesTheStaleVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, created) = await StartUnconfirmedPatchAsync(true, false, cancellationToken);

        // Act
        using var retry = await SendConditionalAsync(
            HttpMethod.Patch,
            path,
            CommitActor,
            TitlePatch,
            created,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, retry.StatusCode);
        using var retried = await ReadAsync(retry, cancellationToken);
        var retryAudit = await ReadAuditAsync(cancellationToken);
        Assert.Equal((int)retry.StatusCode, retryAudit.HttpStatus);
        Assert.Equal("RolledBack", retryAudit.ResourceEffect);
        Assert.Equal(
            "412",
            retried
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(2, await CountJournalEntriesAsync(cancellationToken));
    }

    private async Task<(string Path, EntityTagHeaderValue Created)> CreateCommitUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/lifecycle/Users",
            CommitActor,
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"commit-test","title":"initial"}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);
        RequireOutcome("Committed", (await ReadAuditAsync(cancellationToken)).ResourceEffect);
        if (created.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value created.Headers.ETag is missing.");
        }

        return ("/lifecycle/Users/"
            + original
                .RootElement
                .GetProperty("id")
                .GetString(), created.Headers.ETag);
    }

    private async Task<(string Path, EntityTagHeaderValue Created)> StartUnconfirmedPatchAsync(
        bool afterCommit,
        bool bindRetry,
        CancellationToken cancellationToken
    )
    {
        var (path, created) = await CreateCommitUserAsync(cancellationToken);
        BindRetry(bindRetry);
        _commitFault = new ScimCommitConflict(afterCommit);
        using var failed = await SendConditionalAsync(
            HttpMethod.Patch,
            path,
            CommitActor,
            TitlePatch,
            created,
            null,
            cancellationToken);

        RequireOutcome(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        await ReadAuditAsync(cancellationToken);
        _commitFault = null;

        return (path, created);
    }

    private void BindRetry(
        bool bindRetry
    )
    {
        if (bindRetry)
        {
            App.Services.GetRequiredService<Access>()
                .LogicalWrite = new ScimLogicalWriteIdentity("title-change", "caller", "grant");
        }
    }

    private async Task<ScimAccessObservation> ReadAuditAsync(
        CancellationToken cancellationToken
    ) => await _audit.Events.Reader.ReadAsync(cancellationToken);
}
