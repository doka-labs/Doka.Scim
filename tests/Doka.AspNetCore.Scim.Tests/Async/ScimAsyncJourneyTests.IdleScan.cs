using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task PostUser_IdleScanLooksForWorkAtCapacityOne_AdmitsTheRequestWithoutAHeldPermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = new WorkerStatements();
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton(new ScimAdmissionOptions { Capacity = 1 });
                    builder.Services.AddDbContext<Host>(options => options.AddInterceptors(observer));
                },
            },
            cancellationToken);

        var (looking, proceed) = observer.PauseBeforeThePendingCheck();
        await looking.WaitAsync(cancellationToken);

        // Act
        var whileLooking = ScimAdmission.GetSnapshot(App.Services);
        using var created = await SendAsync(HttpMethod.Post, "Users", AcceptedUser, cancellationToken);
        var text = await created.Content.ReadAsStringAsync(cancellationToken);
        proceed.SetResult();

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(1, 0, 0, 0, 0), ScimAdmissionCounts.Of(whileLooking));
        Assert.True(created.StatusCode == HttpStatusCode.Created, $"{(int)created.StatusCode} {text}");
    }

    [Fact]
    public async Task WorkerScan_QueueIsIdle_NeverAsksForAPermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = new WorkerStatements();
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimAdmissionCoordinator>(probe);
                    builder.Services.AddDbContext<Host>(options => options.AddInterceptors(observer));
                },
            },
            cancellationToken);

        // Act
        await observer
            .ScansAsync(4)
            .WaitAsync(cancellationToken);

        // Assert
        Assert.Equal(0, probe.Attempts);
        Assert.Equal(0, probe.Entries);
        Assert.Equal(0, probe.Peak);
    }

    [Fact]
    public async Task WorkerScan_FindsPendingWork_AsksForItsPermitAsAWorker()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var observer = await RestartObservedAsync(1, cancellationToken);
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AcceptedUser) { Async = true },
            cancellationToken);

        var (claimed, proceed) = observer.PauseAfter(ClaimStatement.Claim);

        // Act
        _authority.CanRun = true;
        await claimed.WaitAsync(cancellationToken);
        var whileWorking = ScimAdmission.GetSnapshot(App.Services);
        proceed.SetResult();

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(new ScimAdmissionSnapshot(1, 0, 1, 0, 0), ScimAdmissionCounts.Of(whileWorking));
    }
}
