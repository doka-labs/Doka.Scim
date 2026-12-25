using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string WaitedSubjectUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"waited-subject"}""";

    private const string UpdatedSubjectPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"displayName",
        "value":"updated"}]}
        """;

    [Theory]
    [InlineData(true, "other-subject")]
    [InlineData(true, "other-resource")]
    [InlineData(false, "other-subject")]
    [InlineData(false, "other-resource")]
    public async Task SendWaitedMe_SubjectReboundBeforeDisclosure_Returns404WithoutLocationOrUser(
        bool creating,
        string finalBinding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeWaitedSubjectAsync(creating, finalBinding, cancellationToken);

        // Act
        using var response = await SendWaitedMeAsync(creating, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
        var body = await ReadAsync(response, cancellationToken);
        Assert.False(body.TryGetProperty("userName", out _));
        Assert.Equal(
            "404",
            body
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(true, HttpStatusCode.Created)]
    [InlineData(false, HttpStatusCode.OK)]
    public async Task SendWaitedMe_SameSubjectAtDisclosure_ReturnsTheUserAtItsLocation(
        bool creating,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeWaitedSubjectAsync(creating, "same", cancellationToken);

        // Act
        using var response = await SendWaitedMeAsync(creating, cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        Assert.EndsWith(
            "/Users/" + _authority.AliasSubject,
            Assert.IsType<Uri>(response.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            StringComparison.Ordinal);

        Assert.Equal(
            "waited-subject",
            (await ReadAsync(response, cancellationToken))
            .GetProperty("userName")
            .GetString());
    }

    [Theory]
    [InlineData(true, "same", 1)]
    [InlineData(true, "other-subject", 1)]
    [InlineData(true, "other-resource", 1)]
    [InlineData(false, "same", 2)]
    [InlineData(false, "other-subject", 2)]
    [InlineData(false, "other-resource", 2)]
    public async Task SendWaitedMe_AnyFinalBinding_CommitsTheWriteOnce(
        bool creating,
        string finalBinding,
        int journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeWaitedSubjectAsync(creating, finalBinding, cancellationToken);

        // Act
        using var response = await SendWaitedMeAsync(creating, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            1,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            journal,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [InlineData("before-acceptance")]
    [InlineData("before-response")]
    public async Task PatchMe_SubjectChangesBeforeTheResponse_Returns404WithoutLocationOrTransaction(
        string subjectChange
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateBoundSubjectAsync(subjectChange, cancellationToken);

        // Act
        using var submitted = await SendAsync(
            HttpMethod.Patch,
            "Me",
            new AsyncSend(UpdatedSubjectPatch) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, submitted.StatusCode);
        Assert.Null(submitted.Headers.Location);
        Assert.False(submitted.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [InlineData("after-acceptance")]
    [InlineData("unchanged")]
    public async Task PatchMe_SubjectBoundThroughTheResponse_Returns202AtTheUserLocation(
        string subjectChange
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = await CreateBoundSubjectAsync(subjectChange, cancellationToken);

        // Act
        using var submitted = await SendAsync(
            HttpMethod.Patch,
            "Me",
            new AsyncSend(UpdatedSubjectPatch) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        Assert.Equal(subject.Location, submitted.Headers.Location);
    }

    [Fact]
    public async Task GetAsyncResult_AcceptedMePatchOfTheBoundSubject_Completes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateBoundSubjectAsync("unchanged", cancellationToken);
        using var submitted = await SendAsync(
            HttpMethod.Patch,
            "Me",
            new AsyncSend(UpdatedSubjectPatch) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, submitted.StatusCode);
        _authority.AliasKey = "subject-one";
        _authority.CanRun = true;

        // Act
        var result = await ResultAsync(
            "AsyncResults/"
            + submitted
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        // Assert
        var claims = ScimSetCodec.Verify(result, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "200",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_AcceptedMePatchAfterTheSubjectChanged_CompletesWith404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateBoundSubjectAsync("after-acceptance", cancellationToken);
        using var submitted = await SendAsync(
            HttpMethod.Patch,
            "Me",
            new AsyncSend(UpdatedSubjectPatch) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, submitted.StatusCode);
        _authority.AliasKey = "subject-two";
        _authority.CanRun = true;

        // Act
        var result = await ResultAsync(
            "AsyncResults/"
            + submitted
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        // Assert
        var claims = ScimSetCodec.Verify(result, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "404",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData("before-acceptance", null, true)]
    [InlineData("after-acceptance", null, true)]
    [InlineData("before-response", null, true)]
    [InlineData("unchanged", "updated", false)]
    public async Task GetUser_AfterTheMePatch_ChangesOnlyWhenTheSubjectStayedBound(
        string subjectChange,
        string? displayName,
        bool sameVersion
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = await RunMePatchAsync(subjectChange, cancellationToken);

        // Act
        using var current = await SendAsync(HttpMethod.Get, "Users/" + subject.Id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        var retained = await ReadAsync(current, cancellationToken);
        Assert.Equal(
            displayName,
            retained.TryGetProperty("displayName", out var display)
                ? display.GetString()
                : null);

        Assert.Equal(
            sameVersion,
            subject.Version
            == retained
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData("before-acceptance", 0, 1)]
    [InlineData("after-acceptance", 1, 1)]
    [InlineData("before-response", 1, 1)]
    [InlineData("unchanged", 1, 2)]
    public async Task PatchMe_AnySubjectChange_StoresTheOperationOnlyWhenAcceptedAndJournalsOnlyACommit(
        string subjectChange,
        int operations,
        int journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await RunMePatchAsync(subjectChange, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            operations,
            await db
                .Set<ScimAsyncOperation>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            journal,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Binds the Me alias to "original-subject" (and to a seeded user when not creating), and rebinds it while the
    /// historical grant is checked: to the same resource, to another subject key, or to another resource.
    /// </summary>
    private async Task ArrangeWaitedSubjectAsync(
        bool creating,
        string finalBinding,
        CancellationToken cancellationToken
    )
    {
        if (!creating)
        {
            using var seed = await SendAsync(HttpMethod.Post, "Users", WaitedSubjectUser, cancellationToken);
            RequireOutcome(HttpStatusCode.Created, seed.StatusCode);
            _authority.AliasSubject = (await ReadAsync(seed, cancellationToken))
                .GetProperty("id")
                .GetString();
        }

        _authority.AliasKey = "original-subject";
        _authority.CanRun = true;
        _authority.BeforeHistoricalGrant = id =>
        {
            _authority.AliasSubject = finalBinding == "other-resource"
                ? "another-resource"
                : id;

            if (finalBinding == "other-subject")
            {
                _authority.AliasKey = "different-subject";
            }
        };
    }

    private Task<HttpResponseMessage> SendWaitedMeAsync(
        bool creating,
        CancellationToken cancellationToken
    ) => SendAsync(
        creating
            ? HttpMethod.Post
            : HttpMethod.Patch,
        "Me",
        new AsyncSend(
            creating
                ? WaitedSubjectUser
                : CommittedDisplayPatch)
        {
            Async = true,
            Wait = 5,
        },
        cancellationToken);

    /// <summary>
    /// Creates a user bound to the Me alias "subject-one" with the worker held, and arranges the alias to move to
    /// "subject-two" right after the first alias resolution or right after the second one.
    /// </summary>
    private async Task<BoundSubject> CreateBoundSubjectAsync(
        string subjectChange,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        var document = await ReadAsync(created, cancellationToken);
        if (document
                .GetProperty("id")
                .GetString() is not { } id)
        {
            throw new InvalidOperationException("The arranged value is no string.");
        }

        _authority.AliasSubject = id;
        _authority.AliasKey = "subject-one";
        _authority.CanRun = false;
        if (subjectChange == "before-acceptance")
        {
            _authority.AfterAliasResolution = () => _authority.AliasKey = "subject-two";
        }

        if (subjectChange == "before-response")
        {
            _authority.AfterAliasResolution =
                () => _authority.AfterAliasResolution = () => _authority.AliasKey = "subject-two";
        }

        return new BoundSubject(
            id,
            created.Headers.Location,
            document
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    /// <summary>
    /// Sends the deferred Me patch and, when it was accepted, moves the alias as arranged and runs it.
    /// </summary>
    private async Task<BoundSubject> RunMePatchAsync(
        string subjectChange,
        CancellationToken cancellationToken
    )
    {
        var subject = await CreateBoundSubjectAsync(subjectChange, cancellationToken);
        using var submitted = await SendAsync(
            HttpMethod.Patch,
            "Me",
            new AsyncSend(UpdatedSubjectPatch) { Async = true },
            cancellationToken);

        if (submitted.StatusCode != HttpStatusCode.Accepted)
        {
            return subject;
        }

        if (subjectChange != "unchanged")
        {
            _authority.AliasKey = "subject-two";
        }

        _authority.CanRun = true;
        await ResultAsync(
            "AsyncResults/"
            + submitted
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        return subject;
    }

    private sealed record BoundSubject(
        string Id,
        Uri? Location,
        string? Version
    );
}
