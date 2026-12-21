using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on the nesting depth and the filter limits of search requests.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const string AllowedLiteral = "userName eq \"allowed\"";

    [Theory]
    [InlineData(null, 63)]
    [InlineData(null, 64)]
    [InlineData(3, 3)]
    [InlineData(80, 80)]
    public async Task PostSearch_UnknownContainersWithinTheDepthLimit_IgnoresThemAndReturnsAnEmptyPage(
        int? configured,
        int depth
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { Depth = configured }, cancellationToken);

        // Act
        using var response = await host.SendNestedSearchAsync(depth, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resources = (await BodyAsync(response, cancellationToken))["Resources"];
        Assert.NotNull(resources);
        Assert.Empty(resources.AsArray());
    }

    [Theory]
    [InlineData(null, 65)]
    [InlineData(3, 4)]
    [InlineData(80, 81)]
    public async Task PostSearch_UnknownContainersBeyondTheDepthLimit_IsRejectedWithoutEchoingTheInput(
        int? configured,
        int depth
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { Depth = configured }, cancellationToken);

        // Act
        using var response = await host.SendNestedSearchAsync(depth, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await BodyAsync(response, cancellationToken);
        Assert.Equal("400", (string?)body["status"]);
        Assert.False(body.ContainsKey("scimType"));
        Assert.DoesNotContain("reserved", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "conditions-99")]
    [InlineData(true, "conditions-99")]
    [InlineData(false, "conditions-100")]
    [InlineData(true, "conditions-100")]
    [InlineData(false, "conditions-101-raised")]
    [InlineData(true, "conditions-101-raised")]
    [InlineData(false, "groups-32")]
    [InlineData(true, "groups-32")]
    [InlineData(false, "depth-2")]
    [InlineData(true, "depth-2")]
    [InlineData(false, "bytes-at-limit")]
    [InlineData(true, "bytes-at-limit")]
    public async Task Search_FilterWithinItsLimits_ReturnsTheMatch(
        bool post,
        string limit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("allowed", cancellationToken);
        var filterCase = FilterLimitCase.Named(limit);
        App.Services.GetRequiredService<FixturePolicies>()
            .FilterLimits = filterCase.Limits;

        // Act
        using var response = await SendFilterAsync(post, filterCase.Filter, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resources = (await BodyAsync(response, cancellationToken))["Resources"];
        Assert.NotNull(resources);
        Assert.Equal(
            "allowed",
            (string?)Assert
                .Single(resources.AsArray())?["userName"]);
    }

    [Theory]
    [InlineData(false, "conditions-101")]
    [InlineData(true, "conditions-101")]
    [InlineData(false, "groups-33")]
    [InlineData(true, "groups-33")]
    [InlineData(false, "depth-3")]
    [InlineData(true, "depth-3")]
    [InlineData(false, "bytes-over-limit")]
    [InlineData(true, "bytes-over-limit")]
    public async Task Search_FilterOverALimit_IsRejectedNamingTheLimitWithoutTheMatch(
        bool post,
        string limit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("allowed", cancellationToken);
        var filterCase = FilterLimitCase.Named(limit);
        App.Services.GetRequiredService<FixturePolicies>()
            .FilterLimits = filterCase.Limits;

        // Act
        using var response = await SendFilterAsync(post, filterCase.Filter, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await BodyAsync(response, cancellationToken);
        Assert.Contains(filterCase.Exceeded, (string?)body["detail"], StringComparison.Ordinal);
        Assert.False(body.ContainsKey("scimType"));
        Assert.DoesNotContain("allowed", body.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>Posts a search whose unknown member nests arrays to the given depth.</summary>
    private async Task<HttpResponseMessage> SendNestedSearchAsync(
        int depth,
        CancellationToken cancellationToken
    )
    {
        var json = "{\"schemas\":[\""
            + SearchSchema
            + "\"],\"unknown\":"
            + new string('[', depth - 1)
            + "\"[ignored] reserved\""
            + new string(']', depth - 1)
            + "}";

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("Users/.search", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "alice");
        request.Headers.TransferEncodingChunked = true;
        request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");

        return await Client.SendAsync(request, cancellationToken);
    }

    /// <summary>Searches users with the filter in a POST body or in the request URI.</summary>
    private Task<HttpResponseMessage> SendFilterAsync(
        bool post,
        string filter,
        CancellationToken cancellationToken
    ) => post
        ? SendAsync(
            "Users/.search",
            "alice",
            new JsonObject
            {
                ["schemas"] = new JsonArray(SearchSchema),
                ["filter"] = filter,
            },
            cancellationToken)
        : SendAsync("Users?filter=" + Uri.EscapeDataString(filter), "alice", cancellationToken);

    /// <summary>A filter around the user allowed, the limits it runs under and the limit it exceeds, if any.</summary>
    private sealed record FilterLimitCase(
        string Filter,
        ScimFilterLimits Limits,
        string Exceeded
    )
    {
        /// <summary>Builds the named case: the conditions, groups, depth or UTF-8 size of the filter.</summary>
        internal static FilterLimitCase Named(
            string name
        )
        {
            const string unicode = " or userName eq \"\u00e4\"";
            var text = AllowedLiteral + unicode;
            var bytes = Encoding.UTF8.GetByteCount(text);

            return name switch
            {
                "conditions-99" => new FilterLimitCase(Alternatives(99), new ScimFilterLimits(), string.Empty),
                "conditions-100" => new FilterLimitCase(Alternatives(100), new ScimFilterLimits(), string.Empty),
                "conditions-101" => new FilterLimitCase(
                    Alternatives(101),
                    new ScimFilterLimits(),
                    "atomic conditions (maximum 100)"),
                "conditions-101-raised" => new FilterLimitCase(
                    Alternatives(101),
                    new ScimFilterLimits(maximumConditions: 101),
                    string.Empty),
                "groups-32" => new FilterLimitCase(Grouped(32), new ScimFilterLimits(), string.Empty),
                "groups-33" => new FilterLimitCase(
                    Grouped(33),
                    new ScimFilterLimits(),
                    "open groups or value paths (maximum 32)"),
                "depth-2" => new FilterLimitCase(Grouped(2), new ScimFilterLimits(maximumDepth: 2), string.Empty),
                "depth-3" => new FilterLimitCase(
                    Grouped(3),
                    new ScimFilterLimits(maximumDepth: 2),
                    "open groups or value paths (maximum 2)"),
                "bytes-at-limit" => new FilterLimitCase(
                    text,
                    new ScimFilterLimits(maximumUtf8Bytes: bytes),
                    string.Empty),
                "bytes-over-limit" => new FilterLimitCase(
                    text,
                    new ScimFilterLimits(maximumUtf8Bytes: bytes - 1),
                    FormattableString.Invariant($"UTF-8 bytes (maximum {bytes - 1})")),
                _ => throw new ArgumentOutOfRangeException(nameof(name)),
            };
        }

        private static string Alternatives(
            int count
        ) => string.Join(" or ", Enumerable.Repeat(AllowedLiteral, count));

        private static string Grouped(
            int depth
        ) => new string('(', depth) + AllowedLiteral + new string(')', depth);
    }
}
