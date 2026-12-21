using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly Dictionary<string, Func<ScimSetFeed, ScimSetFeed>> s_otherFeedBindings = new()
    {
        ["feed"] = feed => feed with { FeedId = "other" },
        ["incarnation"] = feed => feed with { Incarnation = "other" },
        ["receiver"] = feed => feed with { ReceiverId = "other" },
        ["actor"] =
            feed => feed with
            {
                Scope = new ScimProvisioningScope(feed.Scope.TenantId, feed.Scope.SourceId, "other"),
            },
        ["source"] =
            feed => feed with
            {
                Scope = new ScimProvisioningScope(feed.Scope.TenantId, "other", feed.Scope.ActorId),
            },
        ["tenant"] =
            feed => feed with
            {
                Scope = new ScimProvisioningScope("other", feed.Scope.SourceId, feed.Scope.ActorId),
            },
        ["issuer"] = feed => feed with { Issuer = "https://other.example" },
        ["audience"] = feed => feed with { Audience = "https://other.example" },
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_AfterARestartWithTheSameFeedBinding_ReturnsTheOriginalCompletion(
        bool withFeed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var history = await CompleteFeedHistoryAsync(withFeed, cancellationToken);

        // Act
        var again = await ResultAsync(history.Route, cancellationToken);

        // Assert
        Assert.Equal(history.Original, again);
    }

    [Fact]
    public async Task RecoverAsync_CompletionFeedAfterARestart_ReturnsTheOriginalCompletion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var history = await CompleteFeedHistoryAsync(true, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(
            history.Original,
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        await using var di = App.Services.CreateAsyncScope();
        var service = di.ServiceProvider.GetRequiredService<ScimSetFeedService>();

        // Act
        var recovered = await service.RecoverAsync(
            Authority.Principal("original"),
            "completions",
            false,
            Assert.IsType<string>(
                claims
                    .GetProperty("jti")
                    .GetString(),
                exactMatch: false),
            cancellationToken);

        // Assert
        Assert.Equal(history.Original, recovered);
    }

    [Fact]
    public async Task GetAsyncResult_FeedDisclosureRevisionChangedAfterARestart_Returns404WithoutValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var history = await CompleteFeedHistoryAsync(true, cancellationToken);
        history.Binding.Revision = "feed-2";

        // Act
        using var denied = await SendAsync(HttpMethod.Get, history.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Null(denied.Headers.ETag);
    }

    [Theory]
    [InlineData("feed")]
    [InlineData("incarnation")]
    [InlineData("receiver")]
    [InlineData("actor")]
    [InlineData("source")]
    [InlineData("tenant")]
    [InlineData("issuer")]
    [InlineData("audience")]
    public async Task GetAsyncResult_HistoricalFeedOfAnotherBinding_Returns404WithoutValidator(
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var history = await CompleteFeedHistoryAsync(true, cancellationToken);
        history.Binding.HistoricalFeed = s_otherFeedBindings[change];

        // Act
        using var other = await SendAsync(HttpMethod.Get, history.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Null(other.Headers.ETag);
    }

    [Fact]
    public async Task GetAsyncResult_HistoricalFeedRestoredAfterMismatchedReads_ReturnsTheOriginalCompletion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var history = await CompleteFeedHistoryAsync(true, cancellationToken);
        foreach (var transform in s_otherFeedBindings.Values)
        {
            history.Binding.HistoricalFeed = transform;
            using var other = await SendAsync(HttpMethod.Get, history.Route, cancellationToken);
            RequireOutcome(HttpStatusCode.NotFound, other.StatusCode);
        }

        history.Binding.HistoricalFeed = null;

        // Act
        var restored = await ResultAsync(history.Route, cancellationToken);

        // Assert
        Assert.Equal(history.Original, restored);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HeadAsyncResult_FeedPresenceChangedAfterTheCompletion_Returns404WithoutValidator(
        bool withFeed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var history = await CompleteFeedHistoryAsync(withFeed, cancellationToken);
        history.Binding.WithFeed = !withFeed;

        // Act
        using var changed = await SendAsync(HttpMethod.Head, history.Route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, changed.StatusCode);
        Assert.Null(changed.Headers.ETag);
    }

    private async Task<FeedHistory> CompleteFeedHistoryAsync(
        bool withFeed,
        CancellationToken cancellationToken
    )
    {
        await RestartBindingAsync(new BindingAuthority(_authority) { WithFeed = withFeed }, cancellationToken);
        _authority.CanRun = true;
        using var submitted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"feed-history"}
                """) { Async = true },
            cancellationToken);

        var route = "AsyncResults/"
            + submitted
                .Headers
                .GetValues("Set-Txn")
                .Single();

        var original = await ResultAsync(route, cancellationToken);
        var replacement = new BindingAuthority(_authority) { WithFeed = withFeed };
        await RestartBindingAsync(replacement, cancellationToken);

        return new FeedHistory(replacement, route, original);
    }

    private async Task RestartBindingAsync(
        BindingAuthority binding,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimAsyncAuthority>(binding);
                    builder.Services.AddSingleton<IScimSetFeedAuthority>(binding);
                },
            },
            cancellationToken);
    }

    private sealed record FeedHistory(
        BindingAuthority Binding,
        string Route,
        string Original
    );

    private sealed class BindingAuthority : IScimAsyncAuthority, IScimSetFeedAuthority
    {
        private readonly Authority _inner;

        internal volatile string Revision = "feed-1";
        internal volatile bool WithFeed = true;

        public BindingAuthority(
            Authority inner
        )
        {
            _inner = inner;
        }

        internal Func<ScimSetFeed, ScimSetFeed>? HistoricalFeed { get; set; }

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => _inner.IdentifyAsync(caller, cancellationToken);

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        ) => _inner.RestoreAsync(original, cancellationToken);

        public async Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        )
        {
            var grant = await _inner.ResolveAsync(
                caller,
                resourceType,
                method,
                resourceId,
                historicalResult,
                cancellationToken);

            if (grant is null)
            {
                return null;
            }

            var feed = WithFeed
                ? Assert.IsType<ScimSetFeed>(grant.CompletionFeed, exactMatch: false) with
                {
                    DisclosureRevision = Revision,
                }
                : null;

            if (feed is not null
                && historicalResult
                && HistoricalFeed is { } transform)
            {
                feed = transform(feed);
            }

            return grant with { CompletionFeed = feed };
        }

        public async Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        )
        {
            var grant = await _inner.ResolveAsync(caller, feedId, operation, cancellationToken);

            return grant is null || !WithFeed
                ? null
                : grant with { Feed = grant.Feed with { DisclosureRevision = Revision } };
        }
    }
}
