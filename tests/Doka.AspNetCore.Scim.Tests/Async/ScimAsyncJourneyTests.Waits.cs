using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

/// <summary>How long a request waits for the completion of the write that it had accepted.</summary>
public sealed partial class ScimAsyncJourneyTests
{
    private const string LongActor = "mode-long";

    private const string WaitingUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"waiting"}""";

    private const string WaitingBulk =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
        + """{"method":"POST","bulkId":"one","path":"/Users","data":"""
        + WaitingUser
        + "}]}";

    /// <summary>The maximum wait in seconds: null for the default, and a shorter and a longer one.</summary>
    public static TheoryData<int?> MaximumWaits => [(int?)null, 10, 45];

    [Theory]
    [MemberData(nameof(MaximumWaits))]
    public async Task PostUser_WaitAboveTheMaximum_Returns202AtTheMaximum(
        int? maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        await RestartWithOptionsAsync(WaitOptions(maximum), clock, cancellationToken);

        // Act
        var sending = PreferAsync("Users", WaitingUser, "respond-async, wait=60", "original", cancellationToken);
        await AcceptedAsync(sending, 1, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds(maximum ?? 30));
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(response.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [MemberData(nameof(MaximumWaits))]
    public async Task PostUser_CompletionJustBeforeTheMaximum_ReturnsTheResult(
        int? maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        await RestartWithOptionsAsync(WaitOptions(maximum), clock, cancellationToken);

        // Act
        var sending = PreferAsync("Users", WaitingUser, "respond-async, wait=60", "original", cancellationToken);
        await AcceptedAsync(sending, 1, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds((maximum ?? 30) - 1));
        _authority.CanRun = true;
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    // WHY: A value that no number type holds is still a valid preference. The provider shortens it instead of
    // rejecting the request. https://www.rfc-editor.org/rfc/rfc7240#section-4.3
    [Theory]
    [InlineData("31")]
    [InlineData("4294967296")]
    [InlineData("9223372036854775808")]
    [InlineData("99999999999999999999999999999999999999999999999999999999999999999999999999999999")]
    public async Task PostUser_WaitOfAnySize_IsShortenedToTheMaximum(
        string wait
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        await RestartWithOptionsAsync(WaitOptions(null), clock, cancellationToken);

        // Act
        var sending = PreferAsync("Users", WaitingUser, "respond-async, wait=" + wait, "original", cancellationToken);

        await AcceptedAsync(sending, 1, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds(30));
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(response.Headers.Contains("Set-Txn"));
    }

    // WHY: Both hosts serve one store during a rolling change of the configuration. The bound of a request belongs to
    // the host that received it.
    [Fact]
    public async Task PostUser_SecondHostWithALongerMaximum_EndsAtTheMaximumOfItsOwnHost()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        await RestartWithOptionsAsync(WaitOptions(10), clock, cancellationToken);
        var sending = PreferAsync("Users", WaitingUser, "respond-async, wait=60", "original", cancellationToken);
        await AcceptedAsync(sending, 1, cancellationToken);
        _retiredHosts.Add((App, Client));
        await StartWithOptionsAsync(WaitOptions(60), clock, cancellationToken);

        // Act
        clock.Advance(TimeSpan.FromSeconds(10));
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_CompletionWithinTheConfiguredWait_ReturnsTheResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        await RestartWithOptionsAsync(DefaultWaitOptions(), clock, cancellationToken);

        // Act
        var sending = PreferAsync("Users", WaitingUser, "respond-async", "original", cancellationToken);
        await AcceptedAsync(sending, 1, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds(7));
        _authority.CanRun = true;
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostUser_OpenAfterTheConfiguredWait_Returns202()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        await RestartWithOptionsAsync(DefaultWaitOptions(), clock, cancellationToken);

        // Act
        var sending = PreferAsync("Users", WaitingUser, "respond-async", "original", cancellationToken);
        await AcceptedAsync(sending, 1, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds(8));
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("respond-async", Assert.Single(response.Headers.GetValues("Preference-Applied")));
    }

    // WHY: The clock of the case stands still, so an answer proves that the request did not wait at all.
    [Fact]
    public async Task PostUser_WaitZeroDespiteAConfiguredWait_Returns202WithoutWaiting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(DefaultWaitOptions(), new AsyncClock(), cancellationToken);

        // Act
        using var response = await PreferAsync(
            "Users",
            WaitingUser,
            "respond-async, wait=0",
            "original",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_QueueStayUsesUpTheConfiguredWait_Returns202WithoutWaitingAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        var probe = new ScimAdmissionProbe(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                MaximumWait = TimeSpan.FromDays(1),
            },
            clock);

        await RestartWithOptionsAsync(
            DefaultWaitOptions(),
            clock,
            cancellationToken,
            services => services.AddSingleton<IScimAdmissionCoordinator>(probe));

        var holder = await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var sending = PreferAsync("Users", WaitingUser, "respond-async", "original", cancellationToken);
        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Advance(TimeSpan.FromSeconds(8));
        holder.Dispose();
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_WaitWithoutAsyncPreferenceInRequestMode_StaysSynchronous(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await PreferAsync(
            WaitingTarget(bulk),
            WaitingBody(bulk),
            "wait=0",
            "original",
            cancellationToken);

        // Assert
        Assert.Equal(
            bulk
                ? HttpStatusCode.OK
                : HttpStatusCode.Created,
            response.StatusCode);

        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Equal(0, await CountAsyncOperationsAsync(cancellationToken));
    }

    // WHY: The threshold belongs to requests that the provider queues on its own. The clock stands still, so a request
    // that used it would never be answered.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_AsyncPreferenceInLongMode_UsesTheConfiguredWaitInsteadOfTheThreshold(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(LongOptions(5), new AsyncClock(), cancellationToken);

        // Act
        using var response = await PreferAsync(
            WaitingTarget(bulk),
            WaitingBody(bulk),
            "respond-async",
            LongActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_LongModeWithoutAThreshold_Returns202AtOnce(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(LongOptions(0), new AsyncClock(), cancellationToken);

        // Act
        using var response = await PreferAsync(
            WaitingTarget(bulk),
            WaitingBody(bulk),
            null,
            LongActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(response.Headers.Contains("Preference-Applied"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_LongModeOpenAtTheThreshold_Returns202(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new AsyncClock();
        await RestartWithOptionsAsync(LongOptions(2), clock, cancellationToken);

        // Act
        var sending = PreferAsync(WaitingTarget(bulk), WaitingBody(bulk), null, LongActor, cancellationToken);
        await AcceptedAsync(sending, 1, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds(2));
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(response.Headers.GetValues("Set-Txn"));
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Created)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task Post_LongModeCompletedBeforeTheThreshold_ReturnsTheOrdinaryAnswer(
        bool bulk,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(LongOptions(2), new AsyncClock(), cancellationToken);
        _authority.CanRun = true;

        // Act
        using var response = await PreferAsync(
            WaitingTarget(bulk),
            WaitingBody(bulk),
            null,
            LongActor,
            cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Equal(1, await CountAsyncOperationsAsync(cancellationToken));
    }

    // WHY: The write is durable before the request waits. A client that gives up must not lose it or cause it twice.
    [Fact]
    public async Task PostUser_ClientDisconnectsWhileWaiting_CompletesTheAcceptedWriteOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(WaitOptions(null), new AsyncClock(), cancellationToken);
        using var abandoned = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sending = PreferAsync("Users", WaitingUser, "respond-async, wait=10", "original", abandoned.Token);
        await AcceptedAsync(sending, 1, cancellationToken);
        await abandoned.CancelAsync();
        RequireOutcome(true, await Record.ExceptionAsync(() => sending) is OperationCanceledException);
        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<Host>();
        var transaction = await context
            .Set<ScimAsyncOperation>()
            .Select(row => EF.Property<string>(row, "TransactionId"))
            .SingleAsync(cancellationToken);

        // Act
        _authority.CanRun = true;
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + transaction, cancellationToken);

        // Assert
        Assert.Equal("201", CompletionStatus(completion));
        Assert.Equal(
            1,
            await context
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await context
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private static string WaitingTarget(
        bool bulk
    ) => bulk
        ? "Bulk"
        : "Users";

    private static string WaitingBody(
        bool bulk
    ) => bulk
        ? WaitingBulk
        : WaitingUser;

    private static ScimAsyncOptions WaitOptions(
        int? maximum
    ) => new()
    {
        WorkerInterval = TimeSpan.FromMilliseconds(50),
        RetryDelay = s_promptRetry,
        MaximumRetryDelay = s_promptRetry,
        MaximumWait = maximum is { } seconds
            ? TimeSpan.FromSeconds(seconds)
            : new ScimAsyncOptions().MaximumWait,
    };

    private static ScimAsyncOptions DefaultWaitOptions() => new()
    {
        WorkerInterval = TimeSpan.FromMilliseconds(50),
        RetryDelay = s_promptRetry,
        MaximumRetryDelay = s_promptRetry,
        WaitWithoutPreference = TimeSpan.FromSeconds(8),
    };

    private static ScimAsyncOptions LongOptions(
        int threshold
    ) => new()
    {
        WorkerInterval = TimeSpan.FromMilliseconds(50),
        RetryDelay = s_promptRetry,
        MaximumRetryDelay = s_promptRetry,
        Mode = ScimAsyncMode.LongRunning,
        LongThreshold = TimeSpan.FromSeconds(threshold),
    };

    private Task StartWithOptionsAsync(
        ScimAsyncOptions options,
        TimeProvider clock,
        CancellationToken cancellationToken
    ) => StartAsync(
        new AsyncHostOptions
        {
            Clock = clock,
            Configure = builder => builder.Services.AddSingleton(options),
        },
        cancellationToken);

    private async Task<HttpResponseMessage> PreferAsync(
        string target,
        string body,
        string? preference,
        string actor,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(target, UriKind.Relative));
        request.Headers.Add("X-Actor", actor);
        if (preference is not null)
        {
            request.Headers.Add("Prefer", preference);
        }

        request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");

        return await Client.SendAsync(request, cancellationToken);
    }

    /// <summary>Waits until the store holds the accepted operations, or fails when the request ended before.</summary>
    private async Task AcceptedAsync(
        Task sending,
        int operations,
        CancellationToken cancellationToken
    )
    {
        while (await CountAsyncOperationsAsync(cancellationToken) < operations)
        {
            if (sending.IsCompleted)
            {
                await sending;
                throw new InvalidOperationException("The request ended before it was accepted.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }
    }

    /// <summary>
    ///     A clock whose timestamps only move when a case advances it. Each reading of the UTC time adds one tick.
    /// </summary>
    private sealed class AsyncClock : TimeProvider
    {
        private long _readings;
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        // WHY: The worker looks again one tick after an attempt without a result. On a clock that stands still, that
        // attempt would never be due.
        public override DateTimeOffset GetUtcNow() => s_resultClockStart.AddTicks(
            Interlocked.Read(ref _ticks) + Interlocked.Increment(ref _readings));

        internal void Advance(
            TimeSpan interval
        ) => Interlocked.Add(ref _ticks, interval.Ticks);
    }
}
