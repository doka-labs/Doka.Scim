using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string LongModeActor = "mode-long";

    [Fact]
    public async Task PostUser_WorkCompletesWithinTheWaitWithoutPreference_ReturnsTheResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(
            WorkerOptions(waitWithoutPreference: TimeSpan.FromHours(1)),
            null,
            cancellationToken);

        _authority.CanRun = true;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostUser_WaitWithoutPreferenceElapses_Returns202OnlyThen()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        await RestartWithOptionsAsync(
            WorkerOptions(waitWithoutPreference: TimeSpan.FromSeconds(7)),
            clock,
            cancellationToken);

        // Act
        var (before, response) = await SendAcrossAsync(
            clock,
            new AsyncSend(QueuedUser) { Async = true },
            TimeSpan.FromSeconds(7),
            cancellationToken);

        // Assert
        using (response)
        {
            Assert.False(before);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Equal("respond-async", Assert.Single(response.Headers.GetValues("Preference-Applied")));
        }
    }

    [Fact]
    public async Task PostUser_ZeroWaitUnderAWaitWithoutPreference_Returns202AtOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(
            WorkerOptions(waitWithoutPreference: TimeSpan.FromHours(1)),
            new RequestClock(),
            cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser)
            {
                Async = true,
                Wait = 0,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_WaitAboveTheMaximum_Returns202AfterTheMaximumAndNamesIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        await RestartWithOptionsAsync(WorkerOptions(maximumWait: TimeSpan.FromSeconds(3)), clock, cancellationToken);

        // Act
        var (before, response) = await SendAcrossAsync(
            clock,
            new AsyncSend(QueuedUser)
            {
                Actor = LongModeActor,
                Wait = 100,
            },
            TimeSpan.FromSeconds(3),
            cancellationToken);

        // Assert
        using (response)
        {
            Assert.False(before);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Equal("wait=3", Assert.Single(response.Headers.GetValues("Preference-Applied")));
        }
    }

    [Fact]
    public async Task PostUser_LongModeWithAThresholdOfZero_Returns202AtOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(
            WorkerOptions(longThreshold: TimeSpan.Zero),
            new RequestClock(),
            cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser) { Actor = LongModeActor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_LongModeWithALongerThreshold_Returns202OnlyAfterIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        await RestartWithOptionsAsync(WorkerOptions(longThreshold: TimeSpan.FromSeconds(9)), clock, cancellationToken);

        // Act
        var (before, response) = await SendAcrossAsync(
            clock,
            new AsyncSend(QueuedUser) { Actor = LongModeActor },
            TimeSpan.FromSeconds(9),
            cancellationToken);

        // Assert
        using (response)
        {
            Assert.False(before);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }
    }

    [Fact]
    public async Task PostUser_LongModeCompletesBeforeTheThreshold_ReturnsTheNormalAnswer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(WorkerOptions(), new RequestClock(), cancellationToken);
        _authority.CanRun = true;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser) { Actor = LongModeActor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Equal(1, await CountAsyncOperationsAsync(cancellationToken));
    }

    [Fact]
    public async Task PostUser_LongModeFailsBeforeTheThreshold_ReturnsTheNormalError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOptionsAsync(WorkerOptions(), new RequestClock(), cancellationToken);
        _authority.CanRun = true;
        using var first = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser) { Actor = LongModeActor },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, first.StatusCode);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser) { Actor = LongModeActor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Equal(
            "uniqueness",
            (await ReadAsync(response, cancellationToken))
            .GetProperty("scimType")
            .GetString());
    }

    [Fact]
    public async Task PostUser_LongModeCompletesExactlyAtTheThreshold_ReturnsTheNormalAnswer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        var admission = new ThresholdAdmission(async readCancellationToken =>
        {
            _authority.CanRun = true;
            await WaitForStoredResultAsync(readCancellationToken);
            clock.Advance(TimeSpan.FromSeconds(5));
        });

        await RestartWithOptionsAsync(
            WorkerOptions(),
            clock,
            cancellationToken,
            services => services.AddSingleton<IScimAdmissionCoordinator>(admission));

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser) { Actor = LongModeActor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_LongModeAcceptedOnlyAfterTheThreshold_Returns202WithoutWaiting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        var probe = await RestartWithQueueAsync(clock, TimeSpan.FromDays(1), cancellationToken);
        var holder = await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var sending = SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser) { Actor = LongModeActor },
            cancellationToken);

        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Advance(TimeSpan.FromSeconds(6));
        await holder.DisposeAsync();
        using var response = await sending;

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(1, await CountAsyncOperationsAsync(cancellationToken));
    }

    private static ScimAsyncOptions WorkerOptions(
        TimeSpan? waitWithoutPreference = null,
        TimeSpan? maximumWait = null,
        TimeSpan? longThreshold = null
    )
    {
        var defaults = new ScimAsyncOptions();

        return new ScimAsyncOptions
        {
            WorkerInterval = TimeSpan.FromMilliseconds(50),
            RetryDelay = s_promptRetry,
            MaximumRetryDelay = s_promptRetry,
            WaitWithoutPreference = waitWithoutPreference ?? defaults.WaitWithoutPreference,
            MaximumWait = maximumWait ?? defaults.MaximumWait,
            LongThreshold = longThreshold ?? defaults.LongThreshold,
        };
    }

    private async Task RestartWithOptionsAsync(
        ScimAsyncOptions options,
        TimeProvider? clock,
        CancellationToken cancellationToken,
        Action<IServiceCollection>? configure = null
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder =>
                {
                    builder.Services.AddSingleton(options);
                    configure?.Invoke(builder.Services);
                },
            },
            cancellationToken);
    }

    /// <summary>
    /// Sends a write no worker may run, moves the clock to one second before the limit and then to it, and reports
    /// whether the answer came before the limit.
    /// </summary>
    private async Task<(bool Before, HttpResponseMessage Response)> SendAcrossAsync(
        RequestClock clock,
        AsyncSend send,
        TimeSpan limit,
        CancellationToken cancellationToken
    )
    {
        var sending = SendAsync(HttpMethod.Post, "Users", send, cancellationToken);
        await WaitForActorOperationAsync(send.Actor, cancellationToken);
        clock.Advance(limit - TimeSpan.FromSeconds(1));

        // WHY: The request looks for its result every 50 ms of real time, so this pause covers several looks at the
        // moved clock.
        await Task.WhenAny(sending, Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken));
        var before = sending.IsCompleted;
        clock.Advance(TimeSpan.FromSeconds(1));

        return (before, await sending);
    }

    private async Task WaitForStoredResultAsync(
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var operations = lifetime
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>();

        while (!await operations.AnyAsync(row => EF.Property<byte[]?>(row, "Result") != null, cancellationToken))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }
    }

    /// <summary>Admits every caller and runs a step before it admits the first look for a completed result.</summary>
    private sealed class ThresholdAdmission : IScimAdmissionCoordinator
    {
        private readonly Func<CancellationToken, Task> _beforeFirstRead;
        private int _reads;

        internal ThresholdAdmission(
            Func<CancellationToken, Task> beforeFirstRead
        )
        {
            _beforeFirstRead = beforeFirstRead;
        }

        public ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IScimAdmissionLease>(new ThresholdLease());

        public async ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        )
        {
            if (use == ScimAdmissionUse.Request
                && Interlocked.Increment(ref _reads) == 1)
            {
                await _beforeFirstRead(cancellationToken);
            }

            return new ThresholdLease();
        }

        private sealed class ThresholdLease : IScimAdmissionLease
        {
            public void Dispose() { }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
