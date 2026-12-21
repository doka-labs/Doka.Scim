namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task SearchBadges_FilterOnTheReadVersion_FindsTheResource(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);

        // Act
        var found = await badge.SearchVersionAsync(badge.OriginalTag, cancellationToken);

        // Assert
        Assert.Equal(1, found.Total);
        Assert.Equal([badge.OriginalTag], found.Versions);
    }

    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task GetBadge_StaleValidatorAfterDisclosureChange_ReturnsANewValidatorWithoutTheSecret(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        badge.ChangeDisclosure();

        // Act
        using var next = await badge.ConditionalAsync(HttpMethod.Get, badge.OriginalTag, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        using var allowed = await ReadAsync(next, cancellationToken);
        Assert.DoesNotContain("synthetic", allowed.RootElement.GetRawText(), StringComparison.Ordinal);
        var current = Assert
            .IsType<EntityTagHeaderValue>(next.Headers.ETag, exactMatch: false)
            .ToString();

        Assert.NotEqual(badge.OriginalTag, current);
        Assert.Equal(
            current,
            allowed
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task HeadBadge_StaleValidatorAfterDisclosureChange_ReturnsTheCurrentValidator(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        var current = await badge.ChangeDisclosureAsync(cancellationToken);

        // Act
        using var head = await badge.ConditionalAsync(HttpMethod.Head, badge.OriginalTag, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(
            current,
            Assert
                .IsType<EntityTagHeaderValue>(head.Headers.ETag, exactMatch: false)
                .ToString());
    }

    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task GetBadge_CurrentValidatorAfterDisclosureChange_ReturnsNotModified(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        var current = await badge.ChangeDisclosureAsync(cancellationToken);

        // Act
        using var revalidated = await badge.ConditionalAsync(HttpMethod.Get, current, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
    }

    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task DeleteBadge_IfMatchStaleValidatorAfterDisclosureChange_ReturnsPreconditionFailed(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        await badge.ChangeDisclosureAsync(cancellationToken);

        // Act
        using var failedWrite = await badge.ConditionalAsync(HttpMethod.Delete, badge.OriginalTag, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, failedWrite.StatusCode);
    }

    [Theory]
    [InlineData("cache", false, 0)]
    [InlineData("cache", true, 1)]
    [InlineData("cache-no-store", false, 0)]
    [InlineData("cache-no-store", true, 1)]
    public async Task SearchBadges_FilterOnVersionAfterDisclosureChange_FindsOnlyTheCurrentVersion(
        string actor,
        bool currentVersion,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        var current = await badge.ChangeDisclosureAsync(cancellationToken);
        var version = currentVersion
            ? current
            : badge.OriginalTag;

        // Act
        var found = await badge.SearchVersionAsync(version, cancellationToken);

        // Assert
        Assert.Equal(expected, found.Total);
        Assert.All(found.Versions, listed => Assert.Equal(version, listed));
    }

    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task GetBadge_CurrentValidatorWithOtherMediaType_ReturnsADifferentValidator(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        var current = await badge.ChangeDisclosureAsync(cancellationToken);

        // Act
        using var otherMedia = await badge.ConditionalAsync(
            HttpMethod.Get,
            current,
            "application/scim+json",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, otherMedia.StatusCode);
        Assert.NotEqual(
            current,
            Assert
                .IsType<EntityTagHeaderValue>(otherMedia.Headers.ETag, exactMatch: false)
                .ToString());
    }

    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task GetBadge_UntrustedForwardedAndEncodingHeaders_KeepsTheCurrentValidator(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        var current = await badge.ChangeDisclosureAsync(cancellationToken);
        using var forwarded = new HttpRequestMessage(HttpMethod.Get, new Uri(badge.Target, UriKind.Relative));
        forwarded.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
        forwarded.Headers.Accept.ParseAdd("application/json");
        forwarded.Headers.Add("Forwarded", "proto=http;host=untrusted.example");
        forwarded.Headers.AcceptEncoding.ParseAdd("gzip");
        forwarded.Headers.IfNoneMatch.ParseAdd(current);

        // Act
        using var retained = await Client.SendAsync(forwarded, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, retained.StatusCode);
        Assert.Equal(
            current,
            Assert
                .IsType<EntityTagHeaderValue>(retained.Headers.ETag, exactMatch: false)
                .ToString());
    }

    [Theory]
    [InlineData("cache")]
    [InlineData("cache-no-store")]
    public async Task DeleteBadge_IfMatchCurrentValidatorAfterDisclosureChange_ReturnsNoContent(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var badge = await DisclosedBadge.CreateAsync(this, actor, cancellationToken);
        var current = await badge.ChangeDisclosureAsync(cancellationToken);

        // Act
        using var validWrite = await badge.ConditionalAsync(HttpMethod.Delete, current, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, validWrite.StatusCode);
    }

    [Fact]
    public async Task GetBadge_DisclosureGenerationChangesDuringTheRead_Returns503WithoutValidatorOrSecret()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateBadgeAsync(
            "cache",
            """{"schemas":["urn:example:badge"],"material":[{"pin":"synthetic"}]}""",
            cancellationToken);

        var target = BadgeCollection + "/" + id + "?attributes=material.pin";
        using var first = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        App.Services.GetRequiredService<CacheCredentialReader>()
            .ChangeOnRelease = true;

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(target, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "cache");
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.IfNoneMatch.Add(Assert.IsType<EntityTagHeaderValue>(first.Headers.ETag, exactMatch: false));

        // Act
        using var changed = await Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, changed.StatusCode);
        Assert.Null(changed.Headers.ETag);
        Assert.DoesNotContain(
            "synthetic",
            await changed.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    // WHY: The badge holds a protected value whose disclosure depends on an independent generation, so changing
    // the generation changes what the caller may read without writing the resource.
    private sealed class DisclosedBadge
    {
        private const string Mask = "attributes=material.pin,meta.version";
        private readonly string _actor;
        private readonly ScimIdentityJourneyTests _journey;

        private DisclosedBadge(
            ScimIdentityJourneyTests journey,
            string actor,
            string id
        )
        {
            _journey = journey;
            _actor = actor;
            Target = BadgeCollection + "/" + id + "?" + Mask;
        }

        internal string Target { get; }
        internal string OriginalTag { get; private set; } = "";

        internal static async Task<DisclosedBadge> CreateAsync(
            ScimIdentityJourneyTests journey,
            string actor,
            CancellationToken cancellationToken
        )
        {
            var id = await journey.CreateBadgeAsync(
                actor,
                """{"schemas":["urn:example:badge"],"material":[{"pin":"synthetic"}]}""",
                cancellationToken);

            var badge = new DisclosedBadge(journey, actor, id);
            using var original = await journey.SendAsync(HttpMethod.Get, badge.Target, actor, cancellationToken);
            using var initial = await ReadAsync(original, cancellationToken);
            badge.OriginalTag = Assert
                .IsType<EntityTagHeaderValue>(original.Headers.ETag, exactMatch: false)
                .ToString();

            RequireOutcome(
                "synthetic",
                initial
                    .RootElement
                    .GetProperty("material")[0]
                    .GetProperty("pin")
                    .GetString());

            return badge;
        }

        internal void ChangeDisclosure() => _journey.App.Services.GetRequiredService<CacheCredentialReader>()
            .Generation++;

        internal async Task<string> ChangeDisclosureAsync(
            CancellationToken cancellationToken
        )
        {
            ChangeDisclosure();
            using var next = await ConditionalAsync(HttpMethod.Get, OriginalTag, cancellationToken);
            RequireOutcome(HttpStatusCode.OK, next.StatusCode);

            return Assert
                .IsType<EntityTagHeaderValue>(next.Headers.ETag, exactMatch: false)
                .ToString();
        }

        internal Task<HttpResponseMessage> ConditionalAsync(
            HttpMethod method,
            string tag,
            CancellationToken cancellationToken
        ) => ConditionalAsync(method, tag, "application/json", cancellationToken);

        internal async Task<HttpResponseMessage> ConditionalAsync(
            HttpMethod method,
            string tag,
            string media,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(Target, UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _actor);
            request.Headers.Accept.ParseAdd(media);
            if (method == HttpMethod.Delete)
            {
                request.Headers.IfMatch.ParseAdd(tag);
            }
            else
            {
                request.Headers.IfNoneMatch.ParseAdd(tag);
            }

            return await _journey.Client.SendAsync(request, cancellationToken);
        }

        internal async Task<(int Total, string?[] Versions)> SearchVersionAsync(
            string tag,
            CancellationToken cancellationToken
        )
        {
            var filter = Uri.EscapeDataString("meta.version eq " + JsonSerializer.Serialize(tag));
            using var page = await _journey.SendAsync(
                HttpMethod.Get,
                BadgeCollection + "?" + Mask + "&filter=" + filter,
                _actor,
                cancellationToken);

            page.EnsureSuccessStatusCode();
            using var result = await ReadAsync(page, cancellationToken);

            return (result
                .RootElement
                .GetProperty("totalResults")
                .GetInt32(), result
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(resource => resource
                    .GetProperty("meta")
                    .GetProperty("version")
                    .GetString())

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
        }
    }
}
