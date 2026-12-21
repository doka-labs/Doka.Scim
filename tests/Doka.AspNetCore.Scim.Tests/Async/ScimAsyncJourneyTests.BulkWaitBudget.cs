using System.Runtime.CompilerServices;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Bulk;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string WaitBudgetBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","bulkId":"one","path":"/Users",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"wait-budget"}}]}
        """;

    [Fact]
    public async Task PostBulk_BusyPollAfterTheDurableAcceptance_Returns202WithoutAPartialResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var poll = await ArrangeBusyBulkPollAsync(cancellationToken);
        await using (poll.Lease)
        {
            poll.Observer.Observing = true;

            // Act
            using var busy = await poll.Pending;

            // Assert
            Assert.Equal(HttpStatusCode.Accepted, busy.StatusCode);
            Assert.Equal(
                poll
                    .Txn
                    .Split(':')[0],
                Assert.Single(busy.Headers.GetValues("Set-Txn")));

            Assert.Equal(0, Volatile.Read(ref poll.Observer.Commands));
            Assert.DoesNotContain(
                "Operations",
                await busy.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task GetBulkChild_AfterTheBusyPoll_CompletesTheAcceptedCreate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var poll = await ArrangeBusyBulkPollAsync(cancellationToken);
        await using (poll.Lease)
        {
            using var busy = await poll.Pending;
            RequireOutcome(HttpStatusCode.Accepted, busy.StatusCode);
        }

        _authority.CanRun = true;

        // Act
        var signed = await ResultAsync("AsyncResults/" + poll.Txn.Replace(':', '/'), cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            poll.Txn,
            claims
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            "201",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());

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
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulk_WaitedWithOneAdmissionSlot_ChecksTheGrantAgainAfterTheRun(
        bool expire
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var reads = await RestartWithSerialBulkWaitAsync(expire, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(WaitBudgetBulk)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        // Assert
        Assert.Equal(2, reads.Value);
    }

    [Fact]
    public async Task PostBulk_WaitedWithinTheReadDeadline_Returns200WithTheBulkResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSerialBulkWaitAsync(false, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(WaitBudgetBulk)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(
            "wait-budget",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostBulk_ReadDeadlinePassedAtTheFinalGrant_Returns503WithoutTheBulkResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSerialBulkWaitAsync(true, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(WaitBudgetBulk)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(
            "Operations",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulk_WaitedWithOneAdmissionSlot_CommitsAndJournalsTheUserOnce(
        bool expire
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSerialBulkWaitAsync(expire, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(WaitBudgetBulk)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            1,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Restarts with one admission slot, sends a waited bulk, waits until its operation is durably accepted, and then
    /// takes the only slot so the waiting poll finds the host busy.
    /// </summary>
    private async Task<BusyBulkPoll> ArrangeBusyBulkPollAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,

                // WHY: A read queued behind the worker must outlast a slow machine; only a defect ends this wait.
                MaximumWait = s_admissionWait,
            },
            TimeProvider.System);

        var accessor = new HttpContextAccessor();
        var observer = new BulkSqlObserver(accessor);
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IHttpContextAccessor>(accessor);
                    builder.Services.AddSingleton<IScimAdmissionCoordinator>(admission);
                    builder.Services.AddDbContext<Host>(options => options.AddInterceptors(observer));
                },
            },
            cancellationToken);

        var pending = SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(WaitBudgetBulk)
            {
                Async = true,
                Wait = 3,
            },
            cancellationToken);

        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();

        while (!await db
            .Set<ScimAsyncOperation>()
            .AnyAsync(cancellationToken))
        {
            await Task.Delay(10, cancellationToken);
        }

        var txn = await db
            .Set<ScimAsyncOperation>()
            .Select(row => EF.Property<string>(row, "TransactionId"))
            .SingleAsync(cancellationToken);

        IScimAdmissionLease? lease;
        while ((lease = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken)) is null)
        {
            await Task.Delay(1, cancellationToken);
        }

        return new BusyBulkPoll(pending, txn, lease, observer);
    }

    /// <summary>
    /// Restarts with one admission slot and serial bulk reservation on a request clock that, when expiring, jumps a
    /// minute at the second historical grant check; returns the counter of those checks.
    /// </summary>
    private async Task<StrongBox<int>> RestartWithSerialBulkWaitAsync(
        bool expire,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var clock = new RequestClock();
        var admission = new ScimLocalAdmission(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
            },
            clock);

        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimAdmissionCoordinator>(admission);
                    builder.Services.AddSingleton(new ScimBulkOptions { ReserveSerialRequest = true });
                },
            },
            cancellationToken);

        _authority.CanRun = true;
        var reads = new StrongBox<int>();
        _authority.CanReadHistoricalSubject = _ =>
        {
            if (Interlocked.Increment(ref reads.Value) == 2 && expire)
            {
                clock.Advance(TimeSpan.FromMinutes(1));
            }

            return true;
        };

        return reads;
    }

    private sealed record BusyBulkPoll(
        Task<HttpResponseMessage> Pending,
        string Txn,
        IScimAdmissionLease Lease,
        BulkSqlObserver Observer
    );

    private sealed class BulkSqlObserver : DbCommandInterceptor
    {
        private readonly IHttpContextAccessor _accessor;

        internal int Commands;
        internal volatile bool Observing;

        public BulkSqlObserver(
            IHttpContextAccessor accessor
        )
        {
            _accessor = accessor;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Observing && _accessor.HttpContext?.Request.Path.Value == "/scim/Bulk")
            {
                Interlocked.Increment(ref Commands);
            }

            return ValueTask.FromResult(result);
        }
    }
}
