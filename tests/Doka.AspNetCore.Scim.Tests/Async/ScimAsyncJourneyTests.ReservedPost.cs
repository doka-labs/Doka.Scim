using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string AliceUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}
        """;

    [Fact]
    public async Task PostUser_AsyncPreference_Returns202WithTheTransactionAndItsResultLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AliceUser) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Empty(await accepted.Content.ReadAsByteArrayAsync(cancellationToken));
        var txn = Assert.Single(accepted.Headers.GetValues("Set-Txn"));
        Assert.Equal("respond-async", Assert.Single(accepted.Headers.GetValues("Preference-Applied")));
        Assert.EndsWith(
            "AsyncResults/" + txn,
            Assert.IsType<Uri>(accepted.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsyncResult_BeforeTheCompletion_AnswersOnlyTheCaller()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await AcceptAliceAsync(cancellationToken);

        // Act
        using var pending = await SendAsync(
            HttpMethod.Get,
            target,
            new AsyncSend { Actor = "original" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
    }

    [Fact]
    public async Task GetAsyncResult_BeforeTheCompletionByAnotherActor_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await AcceptAliceAsync(cancellationToken);

        // Act
        using var pending = await SendAsync(
            HttpMethod.Get,
            target,
            new AsyncSend { Actor = "other" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, pending.StatusCode);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetAsyncResult_ReservedPostAfterARestart_ReturnsTheSignedCompletionOfTheCreatedUser(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (txn, target) = await AcceptAliceAsync(cancellationToken);
        await RestartWithSubjectIdentifiersAsync(tracking, cancellationToken);

        // Act
        var token = await ResultAsync(target, cancellationToken);

        // Assert
        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            txn,
            claims
                .GetProperty("txn")
                .GetString());

        var resource = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            resource
                .GetProperty("status")
                .GetString());

        var id = resource
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        Assert.Equal(
            "/Users/" + id,
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());

        Assert.Equal(
            id,
            claims
                .GetProperty("sub_id")
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetUser_CreatedByTheReservedPost_HasTheVersionTheCompletionReports(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = await CompleteReservedPostAsync(tracking, cancellationToken);

        // Act
        using var read = await SendAsync(HttpMethod.Get, "Users/" + completion.Id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
                .ToString(),
            completion
                .Event
                .GetProperty("version")
                .GetString());

        Assert.Equal(
            read.Headers.ETag.ToString(),
            completion
                .Event
                .GetProperty("response")
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetAsyncResult_CompletedResultReadAgain_ReturnsTheSameToken(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = await CompleteReservedPostAsync(tracking, cancellationToken);

        // Act
        var again = await ResultAsync(completion.Target, cancellationToken);

        // Assert
        Assert.Equal(completion.Token, again);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetAsyncResult_CurrentValidatorOfTheCompletion_Returns304(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = await CompleteReservedPostAsync(tracking, cancellationToken);
        var validator = await ReadCompletionValidatorAsync(completion.Target, cancellationToken);

        // Act
        using var unchanged = await SendConditionalResultAsync(
            HttpMethod.Get,
            completion.Target,
            validator,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task RecoverAsync_CompletionFeed_ReturnsTheSameSignedCompletion(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = await CompleteReservedPostAsync(tracking, cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var feedService = di.ServiceProvider.GetRequiredService<ScimSetFeedService>();

        // Act
        var recovered = await feedService.RecoverAsync(
            Authority.Principal("original"),
            "completions",
            false,
            Assert.IsType<string>(
                completion
                    .Claims
                    .GetProperty("jti")
                    .GetString(),
                exactMatch: false),
            cancellationToken);

        // Assert
        Assert.Equal(completion.Token, recovered);
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task PostUser_DuplicateNameAfterTheCompletion_CompletesWithA409ForItsOwnReservation(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = await CompleteReservedPostAsync(tracking, cancellationToken);
        using var duplicate = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AliceUser) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, duplicate.StatusCode);
        var duplicateTxn = duplicate
            .Headers
            .GetValues("Set-Txn")
            .Single();

        // Act
        var token = await ResultAsync(
            Assert.IsType<Uri>(duplicate.Headers.Location, exactMatch: false)
                .PathAndQuery,
            cancellationToken);

        // Assert
        var failure = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            duplicateTxn,
            failure
                .GetProperty("txn")
                .GetString());

        var failed = failure
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "409",
            failed
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "POST",
            failed
                .GetProperty("method")
                .GetString());

        Assert.False(failed.TryGetProperty("location", out _));
        Assert.False(failed.TryGetProperty("bulkId", out _));
        Assert.Equal(
            "uniqueness",
            failed
                .GetProperty("response")
                .GetProperty("scimType")
                .GetString());

        var reservation = Assert.IsType<string>(
            failure
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString(),
            exactMatch: false);

        Assert.StartsWith("/Users/", reservation, StringComparison.Ordinal);
        Assert.NotEqual("/Users/" + completion.Id, reservation);
        using var uncreated = await SendAsync(HttpMethod.Get, reservation.TrimStart('/'), cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, uncreated.StatusCode);
        await using var di = App.Services.CreateAsyncScope();
        Assert.Equal(
            1,
            await di
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimUser>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll, "GET")]
    [InlineData(QueryTrackingBehavior.TrackAll, "HEAD")]
    [InlineData(QueryTrackingBehavior.NoTracking, "GET")]
    [InlineData(QueryTrackingBehavior.NoTracking, "HEAD")]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "GET")]
    [InlineData(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "HEAD")]
    public async Task ReadAsyncResult_DisclosureRevokedAfterTheCompletion_Returns404WithoutValidatorOrTransaction(
        QueryTrackingBehavior tracking,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var completion = await CompleteReservedPostAsync(tracking, cancellationToken);
        var validator = await ReadCompletionValidatorAsync(completion.Target, cancellationToken);
        _authority.DisclosureRevision = "reduced";

        // Act
        using var revoked = await SendConditionalResultAsync(
            new HttpMethod(method),
            completion.Target,
            validator,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        Assert.Null(revoked.Headers.ETag);
        Assert.False(revoked.Headers.Contains("Set-Txn"));
    }

    private async Task<(string Txn, string Target)> AcceptAliceAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AliceUser) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        return (txn, "AsyncResults/" + txn);
    }

    private async Task RestartWithSubjectIdentifiersAsync(
        QueryTrackingBehavior tracking,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.SubjectPolicy = new ScimSetEventPolicy
        {
            SelectOutboundIdentifiers = uri => new JsonObject
            {
                ["id"] = uri
                    .Split('/')[^1],
            },
        };

        _authority.CanRun = true;
        await StartAsync(new AsyncHostOptions { Tracking = tracking }, cancellationToken);
    }

    private async Task<ReservedPostCompletion> CompleteReservedPostAsync(
        QueryTrackingBehavior tracking,
        CancellationToken cancellationToken
    )
    {
        var (_, target) = await AcceptAliceAsync(cancellationToken);
        await RestartWithSubjectIdentifiersAsync(tracking, cancellationToken);
        var token = await ResultAsync(target, cancellationToken);
        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        var completion = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        return new ReservedPostCompletion(
            target,
            token,
            claims,
            completion,
            completion
                .GetProperty("response")
                .GetProperty("id")
                .GetString());
    }

    private async Task<EntityTagHeaderValue> ReadCompletionValidatorAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        using var head = await SendAsync(HttpMethod.Head, target, cancellationToken);
        if (head.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value head.Headers.ETag is missing.");
        }

        return head.Headers.ETag;
    }

    private async Task<HttpResponseMessage> SendConditionalResultAsync(
        HttpMethod method,
        string target,
        EntityTagHeaderValue validator,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
        request.Headers.Add("X-Actor", "original");
        request.Headers.IfNoneMatch.Add(validator);

        return await Client.SendAsync(request, cancellationToken);
    }

    private sealed record ReservedPostCompletion(
        string Target,
        string Token,
        JsonElement Claims,
        JsonElement Event,
        string? Id
    );
}
