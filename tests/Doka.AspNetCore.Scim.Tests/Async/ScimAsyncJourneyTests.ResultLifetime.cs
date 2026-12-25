using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Async;

/// <summary>How long a result stays readable, and what a changed lifetime does to results that already exist.</summary>
public sealed partial class ScimAsyncJourneyTests
{
    [Theory(Timeout = AttemptLimit)]
    [InlineData(1)]
    [InlineData(14)]
    public async Task ReadResult_JustBeforeTheConfiguredLifetime_ReturnsTheResult(
        int days
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var (path, token) = await ArrangeResultAsync(days, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(days) - TimeSpan.FromSeconds(1));

        // Act
        var read = await ResultAsync(path, cancellationToken);

        // Assert
        Assert.Equal(token, read);
    }

    [Theory(Timeout = AttemptLimit)]
    [InlineData(1)]
    [InlineData(14)]
    public async Task ReadResult_AtTheConfiguredLifetime_ReturnsNoResult(
        int days
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var (path, _) = await ArrangeResultAsync(days, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(days));

        // Act
        using var response = await SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        AssertUnavailable(response);
    }

    // WHY: The lifetime counts from the completion. A client that reads the result again and again, or a host that
    // restarts, must not keep protected data for longer.
    [Fact(Timeout = AttemptLimit)]
    public async Task ReadResult_ReadAcknowledgedAndRestartedBeforeTheLifetime_StillEndsAtTheLifetime()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var (path, _) = await ArrangeResultAsync(7, clock, cancellationToken);
        var completion = (await PollImportFeedAsync("completions", null, cancellationToken)).Single();
        clock.Advance(TimeSpan.FromDays(6));
        await ResultAsync(path, cancellationToken);
        RequireOutcome(0, (await PollImportFeedAsync("completions", completion.Id, cancellationToken)).Count);
        await RestartWithOptionsAsync(LifetimeOptions(7), clock, cancellationToken);
        await ResultAsync(path, cancellationToken);
        clock.Advance(TimeSpan.FromDays(1));

        // Act
        using var response = await SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        AssertUnavailable(response);
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task ReadResult_LifetimeShortenedByARestart_AppliesToTheStoredResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var (path, _) = await ArrangeResultAsync(7, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(2));
        await RestartWithOptionsAsync(LifetimeOptions(1), clock, cancellationToken);

        // Act
        using var response = await SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        AssertUnavailable(response);
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task ReadResult_LifetimeExtendedBeforeTheRemoval_ReturnsTheOriginalToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var (path, token) = await ArrangeResultAsync(7, clock, cancellationToken);
        await StopHostAsync(cancellationToken);
        clock.Advance(TimeSpan.FromDays(8));
        await StartWithOptionsAsync(LifetimeOptions(14), clock, cancellationToken);

        // Act
        var read = await ResultAsync(path, cancellationToken);

        // Assert
        Assert.Equal(token, read);
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task ReadResult_LifetimeExtendedAfterTheRemoval_StaysGone()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var (path, _) = await ArrangeResultAsync(7, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(8));
        await RemovedAsync(path, HttpStatusCode.Gone, cancellationToken);
        await RestartWithOptionsAsync(LifetimeOptions(14), clock, cancellationToken);

        // Act
        using var response = await SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
    }

    [Theory(Timeout = AttemptLimit)]
    [InlineData(false, HttpStatusCode.Gone)]
    [InlineData(true, HttpStatusCode.NotFound)]
    public async Task GetResult_Removed_ReturnsTheScimErrorWithoutResultHeaders(
        bool conceal,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await ArrangeRemovedResultAsync(conceal, cancellationToken);

        // Act
        using var response = await SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        AssertNoResultHeaders(response);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            ((int)status).ToString(CultureInfo.InvariantCulture),
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
    }

    [Theory(Timeout = AttemptLimit)]
    [InlineData(false, HttpStatusCode.Gone)]
    [InlineData(true, HttpStatusCode.NotFound)]
    public async Task HeadResult_Removed_ReturnsTheStatusWithoutBodyOrResultHeaders(
        bool conceal,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await ArrangeRemovedResultAsync(conceal, cancellationToken);

        // Act
        using var response = await SendAsync(HttpMethod.Head, path, cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        AssertNoResultHeaders(response);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    // WHY: Part 0 ends on the first day. Part 1 has no grant and stays open, so that parts 2 and 3 only run once the
    // retry lifetime of part 1 is over. Every part keeps its own index and its own lifetime.
    [Theory(Timeout = AttemptLimit)]
    [InlineData(0, "expired")]
    [InlineData(1, "pending")]
    [InlineData(2, "400")]
    [InlineData(3, "201")]
    public async Task GetBulkChild_FirstPartExpired_LeavesTheOtherPartsUnchanged(
        int index,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, clock) = await ArrangeStaggeredBulkAsync(cancellationToken);
        clock.Advance(TimeSpan.FromDays(3));

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            FormattableString.Invariant($"{directory}/{index}"),
            cancellationToken);

        // Assert
        if (expected == "expired")
        {
            AssertUnavailable(response);
        }
        else if (expected == "pending")
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                expected,
                CompletionStatus(
                    await ReadSignedCompletionAsync(
                        FormattableString.Invariant($"{directory}/{index}"),
                        cancellationToken)));
        }
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task GetBulkDirectory_FirstPartExpired_KeepsTheIndexOfEveryPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, clock) = await ArrangeStaggeredBulkAsync(cancellationToken);
        clock.Advance(TimeSpan.FromDays(3));

        // Act
        using var response = await SendAsync(HttpMethod.Get, directory, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var indexes = await DirectoryIndexesAsync(response, directory, cancellationToken);
        Assert.Equal([0, 1, 2, 3], indexes);
    }

    [Fact(Timeout = AttemptLimit)]
    public async Task GetBulkChild_LaterPartAtItsOwnLifetime_ReturnsNoResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (directory, clock) = await ArrangeStaggeredBulkAsync(cancellationToken);
        clock.Advance(TimeSpan.FromDays(7));

        // Act
        using var response = await SendAsync(HttpMethod.Get, directory + "/3", cancellationToken);

        // Assert
        AssertUnavailable(response);
    }

    // WHY: A lower limit governs new requests. The directory of accepted work must list every part or a client would
    // take a part that is missing for one that never existed.
    [Fact(Timeout = AttemptLimit)]
    public async Task GetBulkDirectory_OperationLimitLoweredAfterTheAcceptance_ListsEveryPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const int limit = 40;
        await RestartWithBulkLimitAsync(limit, cancellationToken);
        var operations = Enumerable
            .Range(0, limit)
            .Select(index => FormattableString.Invariant($$"""{"method":"DELETE","path":"/Users/missing-{{index}}"}"""))
            .ToArray();

        var directory = "AsyncResults/"
            + await AcceptAsync(
                "Bulk",
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
                "Operations":[{{string.Join(',', operations)}}]}
                """,
                cancellationToken);

        await RestartWithBulkLimitAsync(2, cancellationToken);

        // Act
        using var response = await SendAsync(HttpMethod.Get, directory, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            Enumerable
                .Range(0, limit)
                .ToArray(),
            await DirectoryIndexesAsync(response, directory, cancellationToken));

        _authority.CanRun = true;
        var last = await ReadSignedCompletionAsync(
            FormattableString.Invariant($"{directory}/{limit - 1}"),
            cancellationToken);

        Assert.Equal("404", CompletionStatus(last));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task WriteUser_AcceptedWithResourceLocation_LocatesTheUser(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(
            new ScimAsyncOptions
            {
                WorkerInterval = TimeSpan.FromMilliseconds(50),
                UseResourceLocation = true,
            },
            TimeProvider.System,
            cancellationToken);

        var id = await CreateUserAsync("located", cancellationToken);

        // Act
        using var accepted = await SendAsync(
            new HttpMethod(method),
            method == "POST"
                ? "Users"
                : "Users/" + id,
            new AsyncSend(
                method == "PATCH"
                    ? """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"replace","path":"displayName","value":"Located"}]}
                    """
                    : WaitingUser) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var location = Assert.IsType<Uri>(accepted.Headers.Location)
            .AbsoluteUri;

        Assert.DoesNotContain("AsyncResults", location, StringComparison.Ordinal);
        if (method == "POST")
        {
            // WHY: The location of a creation is only useful when it is the address the resource then gets.
            _authority.CanRun = true;
            var completion = await ReadSignedCompletionAsync(
                "AsyncResults/"
                + accepted
                    .Headers
                    .GetValues("Set-Txn")
                    .Single(),
                cancellationToken);

            Assert.EndsWith(
                new Uri(location).AbsolutePath,
                completion
                    .GetProperty("location")
                    .GetString(),
                StringComparison.Ordinal);
        }
        else
        {
            Assert.EndsWith("/Users/" + id, location, StringComparison.Ordinal);
        }
    }

    // WHY: A Bulk request has no single resource, so its Location keeps naming a completion.
    [Fact]
    public async Task PostBulk_AcceptedWithResourceLocation_LocatesTheFirstCompletion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(
            new ScimAsyncOptions
            {
                WorkerInterval = TimeSpan.FromMilliseconds(50),
                UseResourceLocation = true,
            },
            TimeProvider.System,
            cancellationToken);

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(WaitingBulk) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.EndsWith(
            "/AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single()
            + "/0",
            accepted.Headers.Location?.AbsoluteUri,
            StringComparison.Ordinal);
    }

    private static ScimAsyncOptions LifetimeOptions(
        int days,
        bool concealRemoved = false,
        int retryDays = 1
    ) => new()
    {
        WorkerInterval = TimeSpan.FromMilliseconds(50),
        ResultLifetime = TimeSpan.FromDays(days),
        RetryLifetime = TimeSpan.FromDays(retryDays),
        ConcealRemoved = concealRemoved,
    };

    // WHY: The answer is 404 while the expired result is still stored and 410 once the worker removed it. Both are
    // right, and which one a client sees depends on the pass of the worker.
    private static void AssertUnavailable(
        HttpResponseMessage response
    )
    {
        Assert.True(
            response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone,
            response.StatusCode.ToString());

        AssertNoResultHeaders(response);
    }

    private static void AssertNoResultHeaders(
        HttpResponseMessage response
    )
    {
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.False(response.Headers.Contains("Preference-Applied"));
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Headers.ETag);
    }

    private static async Task<int[]> DirectoryIndexesAsync(
        HttpResponseMessage response,
        string directory,
        CancellationToken cancellationToken
    )
    {
        using var links = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        var anchor = Assert.IsType<string>(
            links
                .RootElement
                .GetProperty("linkset")[0]
                .GetProperty("anchor")
                .GetString());

        Assert.EndsWith("/" + directory, anchor, StringComparison.Ordinal);

        return ScimCompletionDirectory
            .Read(links.RootElement, new Uri(anchor), directory["AsyncResults/".Length..])
            .Keys
            .Order()
            .ToArray();
    }

    private async Task StopHostAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
    }

    private async Task RestartWithBulkLimitAsync(
        int limit,
        CancellationToken cancellationToken
    )
    {
        await StopHostAsync(cancellationToken);
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder => builder.Services.AddSingleton(
                    new ScimBulkOptions
                    {
                        IncludeSuccessResponses = true,
                        MaxOperations = limit,
                    }),
            },
            cancellationToken);
    }

    private async Task<(string Path, string Token)> ArrangeResultAsync(
        int days,
        AsyncClock clock,
        CancellationToken cancellationToken
    )
    {
        await RestartWithOptionsAsync(LifetimeOptions(days), clock, cancellationToken);
        _authority.CanRun = true;
        var path = "AsyncResults/" + await AcceptAsync("Users", WaitingUser, cancellationToken);

        return (path, await ResultAsync(path, cancellationToken));
    }

    private async Task<string> ArrangeRemovedResultAsync(
        bool conceal,
        CancellationToken cancellationToken
    )
    {
        var clock = new AsyncClock();
        var (path, _) = await ArrangeResultAsync(7, clock, cancellationToken);
        clock.Advance(TimeSpan.FromDays(8));
        await RemovedAsync(path, HttpStatusCode.Gone, cancellationToken);
        await RestartWithOptionsAsync(LifetimeOptions(7, conceal), clock, cancellationToken);

        return path;
    }

    /// <summary>Waits until the worker removed an expired result.</summary>
    private async Task RemovedAsync(
        string path,
        HttpStatusCode removed,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            using var response = await SendAsync(HttpMethod.Get, path, cancellationToken);
            if (response.StatusCode == removed)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(30), cancellationToken);
        }
    }

    /// <summary>
    /// Accepts four parts and lets them end apart: the first on day 0, the third and fourth on day 4, and the second
    /// never.
    /// </summary>
    private async Task<(string Directory, AsyncClock Clock)> ArrangeStaggeredBulkAsync(
        CancellationToken cancellationToken
    )
    {
        var clock = new AsyncClock();
        var authority = new PartialAuthority(_authority) { Users = UserAnswer.Grant };
        await StopHostAsync(cancellationToken);
        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder =>
                {
                    builder.Services.AddSingleton(LifetimeOptions(7, retryDays: 3));
                    builder.Services.AddSingleton<IScimAsyncAuthority>(authority);
                },
            },
            cancellationToken);

        var first = IndependentGroup.Replace("\"g\"", "\"first\"", StringComparison.Ordinal);
        var directory = "AsyncResults/"
            + await AcceptAsync(
                "Bulk",
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
                "Operations":[{{string.Join(',', first, StuckUser, DependentGroup, IndependentGroup)}}]}
                """,
                cancellationToken);

        authority.Users = UserAnswer.Nothing;
        _authority.CanRun = true;
        await ResultAsync(directory + "/0", cancellationToken);
        clock.Advance(TimeSpan.FromDays(4));
        await ResultAsync(directory + "/2", cancellationToken);
        await ResultAsync(directory + "/3", cancellationToken);

        return (directory, clock);
    }
}
