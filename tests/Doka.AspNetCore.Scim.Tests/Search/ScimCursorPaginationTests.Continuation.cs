using System.Net.Http.Headers;
using Doka.AspNetCore.Scim.Search;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimCursorPaginationTests
{
    private const string FirstPage = "/Users?count=1&sortBy=userName";

    [Fact]
    public async Task GetUsers_ContinuationWithTheInitialParametersInAnotherOrder_ReturnsTheNextPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        var cursor = await FirstCursorAsync(host, cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?cursor=" + cursor + "&sortBy=userName&count=1",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(["bob"], UserNames(page));
    }

    [Theory]
    [InlineData("&sortOrder=descending")]
    [InlineData("&filter=userName%20pr")]
    [InlineData("&attributes=userName")]
    public async Task GetUsers_ContinuationWithAChangedParameter_Returns400InvalidCursor(
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        var cursor = await FirstCursorAsync(host, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            FirstPage + change + "&cursor=" + cursor,
            cancellationToken);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "invalidCursor", InvalidCursor);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("2")]
    public async Task GetUsers_ContinuationWithAChangedCount_Returns400InvalidCount(
        string count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        var cursor = await FirstCursorAsync(host, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "/Users?count=" + count + "&sortBy=userName&cursor=" + cursor,
            cancellationToken);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "invalidCount", InvalidCount);
    }

    [Theory]
    [InlineData("/Groups?count=1&sortBy=userName&cursor=")]
    [InlineData("?count=1&sortBy=userName&cursor=")]
    public async Task GetOtherEndpoint_CursorIssuedForUsers_Returns400InvalidCursor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        var cursor = await FirstCursorAsync(host, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target + cursor, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "invalidCursor", InvalidCursor);
    }

    [Fact]
    public async Task GetUsers_CursorOfAnotherClient_ReturnsTheErrorOfACursorForNoPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        var cursor = await FirstCursorAsync(host, cancellationToken);
        var middle = cursor.Length / 2;
        var forged = cursor[..middle]
            + (cursor[middle] == 'A'
                ? 'B'
                : 'A')
            + cursor[(middle + 1)..];

        // Act
        var foreign = await SendAsCallerAsync(host, "intruder", FirstPage + "&cursor=" + cursor, cancellationToken);
        var missing = await SendAsCallerAsync(host, "client", FirstPage + "&cursor=" + forged, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, foreign.Status);
        AssertError(foreign.Text, HttpStatusCode.BadRequest, "invalidCursor", InvalidCursor);
        Assert.Equal(missing.Status, foreign.Status);
        Assert.Equal(missing.Text, foreign.Text);
        foreach (var name in new[] { "alice", "bob", "carol" })
        {
            Assert.DoesNotContain(name, foreign.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task GetUsers_CursorOneTickBeforeThePublishedTimeout_ReturnsTheNextPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        await using var host = await StartWithLifetimeAsync(clock, cancellationToken);
        var timeout = await PublishedTimeoutAsync(host, cancellationToken);
        var cursor = await FirstCursorAsync(host, cancellationToken);
        clock.Now += timeout - TimeSpan.FromTicks(1);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            FirstPage + "&cursor=" + cursor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(TimeSpan.FromSeconds(75), timeout);
        Assert.Equal(["bob"], UserNames(page));
    }

    [Fact]
    public async Task GetUsers_CursorAtThePublishedTimeout_Returns400ExpiredCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new FixedClock();
        await using var host = await StartWithLifetimeAsync(clock, cancellationToken);
        var timeout = await PublishedTimeoutAsync(host, cancellationToken);
        var cursor = await FirstCursorAsync(host, cancellationToken);
        clock.Now += timeout;

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, FirstPage + "&cursor=" + cursor, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "expiredCursor", "The continuation expired.");
    }

    [Fact]
    public async Task GetUsers_HostInvalidatesTheActor_EndsEveryCursorWithoutWritingPerCursorState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        var queries = new[] { FirstPage, "/Users?count=1&sortBy=displayName", "/Users?count=2&sortBy=userName" };
        List<string> cursors = [];
        foreach (var query in queries)
        {
            var page = await host.ReadAsync(HttpMethod.Get, query, HttpStatusCode.OK, cancellationToken);
            cursors.Add(Text(page, "nextCursor"));
        }

        var rows = await host.CountAsync<ScimCursorReference>(cancellationToken);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            // Act
            await scope
                .ServiceProvider
                .GetRequiredService<IScimCursorAuthorization>()
                .InvalidateAsync(
                    new ScimProvisioningScope(
                        ScimProviderTestPolicy.TenantId,
                        ScimProviderTestPolicy.SourceId,
                        "client"),
                    cancellationToken);
        }

        // Assert
        Assert.Equal(rows, await host.CountAsync<ScimCursorReference>(cancellationToken));
        for (var index = 0; index < queries.Length; index++)
        {
            using var response = await host.SendAsync(
                HttpMethod.Get,
                queries[index] + "&cursor=" + cursors[index],
                cancellationToken);

            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            AssertError(text, HttpStatusCode.BadRequest, "invalidCursor", InvalidCursor);
        }
    }

    [Fact]
    public async Task GetUsers_ContinuationBeyondTheSearchRateBudget_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            null,
            cancellationToken,
            services: collection => collection.AddSingleton(
                new ScimSearchRateOptions { Client = new ScimSearchRateBudget(2, 1, TimeSpan.FromHours(1)) }));

        var cursor = await FirstCursorAsync(host, cancellationToken);
        var second = await host.ReadAsync(
            HttpMethod.Get,
            FirstPage + "&cursor=" + cursor,
            HttpStatusCode.OK,
            cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            FirstPage + "&cursor=" + Text(second, "nextCursor"),
            cancellationToken);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(["bob"], UserNames(second));
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        AssertError(text, HttpStatusCode.TooManyRequests, null, "The search request rate limit is exhausted.");
    }

    [Fact]
    public async Task GetUsers_PaginationDetailsLeftUnpublished_StillApplyTheDefaultsAndLimits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions
            {
                DefaultPageSize = 1,
                MaximumPageSize = 2,
            },
            cancellationToken,
            capabilities: new ScimServiceCapabilities(
                [s_bearer],
                pagination: new ScimPaginationCapabilities(true, true, null, null, null, null)));

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        var (pageStatus, page) = await host.AnswerAsync(HttpMethod.Get, "/Users?sortBy=userName", cancellationToken);
        using var oversized = await host.SendAsync(HttpMethod.Get, "/Users?count=3", cancellationToken);
        var text = await oversized.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            ["cursor", "index"],
            configuration
                .GetProperty("pagination")
                .EnumerateObject()
                .Select(member => member.Name)
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.Equal(["alice"], UserNames(page));
        Assert.True(page.TryGetProperty("nextCursor", out _));
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "invalidCount", InvalidCount);
    }

    private static async Task<string> FirstCursorAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var page = await host.ReadAsync(HttpMethod.Get, FirstPage, HttpStatusCode.OK, cancellationToken);
        if (!UserNames(page)
            .SequenceEqual(["alice"]))
        {
            throw new InvalidOperationException("The arranged first page does not hold exactly the first user.");
        }

        return Text(page, "nextCursor");
    }

    private static async Task<(HttpStatusCode Status, string Text)> SendAsCallerAsync(
        ScimProviderTestHost host,
        string caller,
        string target,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(ScimProviderTestHost.BasePath + target, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", caller);
        using var response = await host.Client.SendAsync(request, cancellationToken);

        return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartWithLifetimeAsync(
        FixedClock clock,
        CancellationToken cancellationToken
    ) => StartAsync(
        new ScimSearchOptions { CursorLifetime = TimeSpan.FromSeconds(75) },
        cancellationToken,
        services: collection => collection.AddSingleton<TimeProvider>(clock));

    private static async Task<TimeSpan> PublishedTimeoutAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var configuration = await host.ReadAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            HttpStatusCode.OK,
            cancellationToken);

        return TimeSpan.FromSeconds(Integer(configuration.GetProperty("pagination"), "cursorTimeout"));
    }

    private sealed class FixedClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(
            2026,
            12,
            1,
            9,
            0,
            0,
            TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
