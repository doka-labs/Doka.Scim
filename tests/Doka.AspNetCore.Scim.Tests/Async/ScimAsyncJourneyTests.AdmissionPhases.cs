using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";

    private const string AcceptedUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"accepted"}
        """;

    // WHY: Long enough that only a test decides whether a queued entry is served, and short enough to end a defect.
    private static readonly TimeSpan s_admissionWait = TimeSpan.FromMinutes(1);

    // WHY: Waiting, being claimed and completing is one sequence; the contract is that snapshot, backlog and record
    // agree on each phase of the same accepted work in this order.
    [Fact]
    public async Task Worker_AcceptedWork_ReadsWaitingThenActiveThenCompletedInSnapshotBacklogAndRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(2, cancellationToken);
        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);

        // Act
        // WHY: With both permits taken outside the worker, it cannot pick the work, which therefore only waits.
        var first = await HoldPermitAsync(cancellationToken);
        var second = await HoldPermitAsync(cancellationToken);
        var waiting = await ObserveAsync(txn, cancellationToken);
        var (working, proceed) = observer.PauseAfter(ClaimStatement.Claim);
        _authority.CanRun = true;
        await first.DisposeAsync();
        await second.DisposeAsync();
        await working.WaitAsync(cancellationToken);
        var active = await ObserveAsync(txn, cancellationToken);
        using var pending = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        proceed.SetResult();
        await ResultAsync("AsyncResults/" + txn, cancellationToken);
        await using var third = await HoldPermitAsync(cancellationToken);
        await using var fourth = await HoldPermitAsync(cancellationToken);
        var completed = await ObserveAsync(txn, cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var evidence = await di
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .EvidenceAsync(txn, s_original, DateTimeOffset.MinValue, cancellationToken);

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(2, 2, 0, 0, 0), ScimAdmissionCounts.Of(waiting.Permits));
        Assert.Equal(new ScimAsyncBacklog(1, 0, 0), waiting.Recent);
        Assert.Equal(new ScimAsyncBacklog(1, 0, 0), waiting.Aged);
        Assert.Null(waiting.Record.Started);
        Assert.Null(waiting.Record.Completed);

        // WHY: The request returned its permit at acceptance and the worker holds exactly one for the same work.
        Assert.Equal(new ScimAdmissionSnapshot(2, 0, 1, 0, 0), ScimAdmissionCounts.Of(active.Permits));
        Assert.Equal(new ScimAsyncBacklog(0, 1, 0), active.Recent);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 1), active.Aged);
        Assert.NotNull(active.Record.Started);
        Assert.Null(active.Record.Completed);
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Equal(txn, Assert.Single(pending.Headers.GetValues("Set-Txn")));
        Assert.Equal(new ScimAdmissionSnapshot(2, 2, 0, 0, 0), ScimAdmissionCounts.Of(completed.Permits));
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), completed.Recent);
        Assert.Equal(new ScimAsyncBacklog(0, 0, 0), completed.Aged);
        Assert.NotNull(completed.Record.Completed);
        Assert.True(completed.Record.Accepted <= completed.Record.Started);
        Assert.True(completed.Record.Started <= completed.Record.Completed);
        Assert.NotNull(evidence);
        Assert.Equal(201, evidence.Status);
        Assert.Equal(completed.Record.Started, evidence.Started);
        Assert.True(evidence.Accepted <= evidence.Started);
        Assert.True(evidence.Started <= evidence.Completed);
    }

    [Fact]
    public async Task PostUser_BudgetFullAfterAnAcceptance_Returns503AndKeepsTheAcceptedWork()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimJumpClock();
        var (probe, observer, txn) = await AcceptBeforeTheBudgetFillsAsync(clock, cancellationToken);
        await using var blocking = await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        _authority.CanRun = true;
        await observer
            .ScansAsync(2)
            .WaitAsync(cancellationToken);

        Task queued;
        do
        {
            queued = probe.QueuedAsync(cancellationToken);
        } while (queued.IsCompleted);

        // Act
        var sending = SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"rejected"}
            """,
            cancellationToken);

        await ScimAdmissionProbe.ReachedAsync(queued, sending);
        clock.Jump(s_admissionWait);
        using var rejected = await sending;
        var text = await rejected.Content.ReadAsStringAsync(cancellationToken);
        var pending = await PhaseAsync(txn, cancellationToken);
        var users = await UserNamesAsync(cancellationToken);

        // Assert
        using var error = JsonDocument.Parse(text);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        Assert.False(rejected.Headers.Contains("Set-Txn"));
        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Occupied,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal((false, false, (int?)null, true), pending);
        Assert.Empty(users);
    }

    [Fact]
    public async Task Worker_PermitReturnedAfterTheBudgetFilled_RunsTheAcceptedWorkOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (probe, observer, txn) = await AcceptBeforeTheBudgetFillsAsync(new ScimJumpClock(), cancellationToken);
        var holder = await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        _authority.CanRun = true;
        await observer
            .ScansAsync(2)
            .WaitAsync(cancellationToken);

        // Act
        await holder.DisposeAsync();
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);
        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        var completed = await PhaseAsync(txn, cancellationToken);
        var users = await UserNamesAsync(cancellationToken);

        // Assert
        Assert.Equal(
            txn,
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

        Assert.Equal((true, true, (int?)201, false), completed);
        Assert.Equal(["accepted"], users);
    }

    private async Task RestartAsync(
        ScimAdmissionProbe probe,
        CancellationToken cancellationToken,
        Action<WebApplicationBuilder>? configure = null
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
                    builder.Services.AddSingleton<IScimAdmissionCoordinator>(probe);
                    configure?.Invoke(builder);
                },
            },
            cancellationToken);
    }

    /// <summary>Accepts one create on a host with a single permit and leaves it pending.</summary>
    private async Task<(ScimAdmissionProbe Probe, WorkerStatements Scans, string Txn)> AcceptBeforeTheBudgetFillsAsync(
        ScimJumpClock clock,
        CancellationToken cancellationToken
    )
    {
        var observer = new WorkerStatements();
        var probe = new ScimAdmissionProbe(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                MaximumWait = s_admissionWait,
            },
            clock);

        await RestartAsync(
            probe,
            cancellationToken,
            builder => builder.Services.AddDbContext<Host>(options => options.AddInterceptors(observer)));

        var txn = await AcceptAsync("Users", AcceptedUser, cancellationToken);

        return (probe, observer, txn);
    }

    private async Task<(bool Started, bool Completed, int? Status, bool Request)> PhaseAsync(
        string txn,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var row = await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>()
            .Where(row => EF.Property<string>(row, "TransactionId") == txn)
            .Select(row => new
            {
                Started = EF.Property<long?>(row, "Started"),
                Completed = EF.Property<long?>(row, "Completed"),
                Status = EF.Property<int?>(row, "Status"),
                Request = EF.Property<byte[]?>(row, "Request"),
            })
            .SingleAsync(cancellationToken);

        return (row.Started is not null, row.Completed is not null, row.Status, row.Request is not null);
    }
}
