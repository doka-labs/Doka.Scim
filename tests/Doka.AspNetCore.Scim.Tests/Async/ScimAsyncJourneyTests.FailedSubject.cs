using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string ReservedSubjectId = "reserved-subject";
    private const string CompetingSubjectId = "competing-subject";
    private const string ReservedSubject = "Users/" + ReservedSubjectId;

    [Fact]
    public async Task PostUser_DeferredWithAHostId_Returns202AtItsResultLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSubjectCandidatesAsync(cancellationToken);

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(ContestedUser("contested")) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = Assert.Single(accepted.Headers.GetValues("Set-Txn"));
        Assert.EndsWith(
            "AsyncResults/" + txn,
            Assert.IsType<Uri>(accepted.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindAsync_DeferredUserCreation_ReservesTheSubjectWhilePending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSubjectCandidatesAsync(cancellationToken);
        var txn = await AcceptContestedUserAsync(cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        // Act
        var pending = await store.FindAsync(txn, s_originalScope, cancellationToken);

        // Assert
        Assert.NotNull(pending);
        Assert.Null(pending.Completed);
        Assert.Equal(ReservedSubjectId, pending.Intent.SubjectId);
    }

    [Fact]
    public async Task GetUser_SubjectReservedByAPendingCreation_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSubjectCandidatesAsync(cancellationToken);
        await AcceptContestedUserAsync(cancellationToken);

        // Act
        using var invisible = await SendAsync(HttpMethod.Get, ReservedSubject, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, invisible.StatusCode);
    }

    [Fact]
    public async Task GetUsers_WhileTheCreationIsPending_CountsNoUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSubjectCandidatesAsync(cancellationToken);
        await AcceptContestedUserAsync(cancellationToken);

        // Act
        var visible = await CountVisibleUsersAsync(cancellationToken);

        // Assert
        Assert.Equal(0, visible);
    }

    [Fact]
    public async Task GetAsyncResult_PendingCreationForAnotherActor_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSubjectCandidatesAsync(cancellationToken);
        var txn = await AcceptContestedUserAsync(cancellationToken);

        // Act
        using var privatePending = await SendAsync(
            HttpMethod.Get,
            "AsyncResults/" + txn,
            new AsyncSend { Actor = "other" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, privatePending.StatusCode);
    }

    [Fact]
    public async Task PostUser_SameNameWhileTheDeferredCreationIsPending_CreatesTheCompetingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ids = await RestartWithSubjectCandidatesAsync(cancellationToken);
        await AcceptContestedUserAsync(cancellationToken);
        ids.Candidate = CompetingSubjectId;

        // Act
        using var competing = await SendAsync(HttpMethod.Post, "Users", ContestedUser("contested"), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, competing.StatusCode);
        Assert.Equal(
            CompetingSubjectId,
            (await ReadAsync(competing, cancellationToken))
            .GetProperty("id")
            .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_CreationThatLostItsName_NamesOnlyTheReservedSubject()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await ArrangeLostNameCreationAsync(cancellationToken);

        // Act
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            txn,
            claims
                .GetProperty("txn")
                .GetString());

        var sub = claims.GetProperty("sub_id");
        Assert.Equal(
            2,
            sub
                .EnumerateObject()
                .Count());

        Assert.Equal(
            "scim",
            sub
                .GetProperty("format")
                .GetString());

        Assert.Equal(
            "/" + ReservedSubject,
            sub
                .GetProperty("uri")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_CreationThatLostItsName_Completes409UniquenessWithoutALocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await ArrangeLostNameCreationAsync(cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(
            "POST",
            completion
                .GetProperty("method")
                .GetString());

        Assert.Equal(
            "409",
            completion
                .GetProperty("status")
                .GetString());

        Assert.False(completion.TryGetProperty("location", out _));
        var error = completion.GetProperty("response");
        Assert.Equal(
            "409",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "uniqueness",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());
    }

    [Fact]
    public async Task GetUser_ReservedSubjectAfterTheFailedCreation_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CompleteLostNameCreationAsync(cancellationToken);

        // Act
        using var noCreatedResource = await SendAsync(HttpMethod.Get, ReservedSubject, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, noCreatedResource.StatusCode);
    }

    [Fact]
    public async Task GetUsers_AfterTheFailedCreation_CountsOnlyTheCompetingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CompleteLostNameCreationAsync(cancellationToken);

        // Act
        var visible = await CountVisibleUsersAsync(cancellationToken);

        // Assert
        Assert.Equal(1, visible);
    }

    [Fact]
    public async Task GetAsyncResult_CreationThatLostItsName_JournalsOnlyTheCompetingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await ArrangeLostNameCreationAsync(cancellationToken);

        // Act
        await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.False(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(entry => entry.ResourceId == ReservedSubjectId, cancellationToken));

        Assert.True(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(entry => entry.ResourceId == CompetingSubjectId, cancellationToken));
    }

    [Fact]
    public async Task GetAsyncResult_FailedCreationForAnotherSource_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await CompleteLostNameCreationAsync(cancellationToken);

        // Act
        using var foreignResult = await SendAsync(
            HttpMethod.Get,
            "AsyncResults/" + txn,
            new AsyncSend { Actor = "other-source" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, foreignResult.StatusCode);
    }

    [Fact]
    public async Task PostUser_HostAllocatedSubjects_AreAllocatedInTheUserInventoryScope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var ids = await RestartWithSubjectCandidatesAsync(cancellationToken);

        // Act
        await CompleteLostNameCreationAsync(ids, cancellationToken);

        // Assert
        Assert.NotEmpty(ids.Recorder.Scopes);
        Assert.All(ids.Recorder.Scopes, scope => Assert.Equal(("tenant", "source", "User"), scope));
    }

    private static string ContestedUser(
        string name
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.User.Id },
            userName = name,
        });

    private async Task<SubjectCandidates> RestartWithSubjectCandidatesAsync(
        CancellationToken cancellationToken
    )
    {
        var ids = new SubjectCandidates();
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator(ids.Recorder.Allocate), cancellationToken);

        return ids;
    }

    private async Task<string> AcceptContestedUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(ContestedUser("contested")) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        return accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }

    /// <summary>
    /// Accepts a deferred creation under the reserved subject, lets a direct creation take the same user name under a
    /// competing id, and lets the worker run with outbound identifiers that only a success would carry.
    /// </summary>
    private async Task<string> ArrangeLostNameCreationAsync(
        CancellationToken cancellationToken
    ) => await ArrangeLostNameCreationAsync(
        await RestartWithSubjectCandidatesAsync(cancellationToken),
        cancellationToken);

    private async Task<string> ArrangeLostNameCreationAsync(
        SubjectCandidates ids,
        CancellationToken cancellationToken
    )
    {
        var txn = await AcceptContestedUserAsync(cancellationToken);
        ids.Candidate = CompetingSubjectId;
        using var competing = await SendAsync(HttpMethod.Post, "Users", ContestedUser("contested"), cancellationToken);
        RequireOutcome(HttpStatusCode.Created, competing.StatusCode);
        _authority.SubjectPolicy = new ScimSetEventPolicy
        {
            SelectOutboundIdentifiers = _ => new JsonObject { ["externalId"] = "success-only" },
        };

        _authority.CanRun = true;

        return txn;
    }

    private async Task<string> CompleteLostNameCreationAsync(
        CancellationToken cancellationToken
    ) => await CompleteLostNameCreationAsync(
        await RestartWithSubjectCandidatesAsync(cancellationToken),
        cancellationToken);

    private async Task<string> CompleteLostNameCreationAsync(
        SubjectCandidates ids,
        CancellationToken cancellationToken
    )
    {
        var txn = await ArrangeLostNameCreationAsync(ids, cancellationToken);
        await ResultAsync("AsyncResults/" + txn, cancellationToken);

        return txn;
    }

    private async Task<int> CountVisibleUsersAsync(
        CancellationToken cancellationToken
    )
    {
        using var page = await SendAsync(HttpMethod.Get, "Users?startIndex=1&count=0", cancellationToken);

        return (await ReadAsync(page, cancellationToken))
            .GetProperty("totalResults")
            .GetInt32();
    }

    /// <summary>
    /// Host id allocator whose next id the test sets between requests; starts with the reserved subject.
    /// </summary>
    private sealed class SubjectCandidates
    {
        internal SubjectCandidates()
        {
            Recorder = new IdAllocationRecorder(_ => Candidate);
        }

        internal string Candidate { get; set; } = ReservedSubjectId;

        internal IdAllocationRecorder Recorder { get; }
    }
}
