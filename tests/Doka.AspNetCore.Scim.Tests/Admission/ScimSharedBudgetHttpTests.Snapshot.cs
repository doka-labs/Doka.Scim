using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimSharedBudgetHttpTests
{
    public static TheoryData<string> SnapshotRequests =>
    [
        "GET /Users/{id}",
        "GET /Users",
        "PATCH /Users/{id}",
        "POST /Bulk",
        "GET /Schemas",
        "GET /ServiceProviderConfig",
    ];

    [Theory]
    [MemberData(nameof(SnapshotRequests))]
    public async Task GetSnapshot_RequestInFlight_CountsOneRequestAndNoOtherUse(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(4),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe(request, id, "in-flight"), cancellationToken);

        // Act
        var snapshot = ScimAdmission.GetSnapshot(host.Services);
        await using var scope = host.Services.CreateAsyncScope();
        var scoped = ScimAdmission.GetSnapshot(scope.ServiceProvider);
        var (finished, text) = await held.FinishAsync(cancellationToken);

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(4, 1, 0, 0, 0), snapshot);
        Assert.Equal(snapshot, scoped);
        Assert.True(finished == HttpStatusCode.OK, $"{(int)finished} {text}");
    }

    [Theory]
    [MemberData(nameof(SnapshotRequests))]
    public async Task GetSnapshot_RequestFinished_ShowsNoOccupancy(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(4),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe(request, id, "in-flight"), cancellationToken);
        var (finished, text) = await held.FinishAsync(cancellationToken);

        // Act
        var snapshot = ScimAdmission.GetSnapshot(host.Services);

        // Assert
        Assert.True(finished == HttpStatusCode.OK, $"{(int)finished} {text}");
        Assert.Equal(new ScimAdmissionSnapshot(4, 0, 0, 0, 0), snapshot);
    }

    [Fact]
    public async Task GetSnapshot_ReservedBulkInFlight_CountsOneSerialReservationAndNoRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            BulkOptions = new ScimBulkOptions { ReserveSerialRequest = true },
            ConfigureServices = Capacity(4),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var held = await HoldAsync(host, policy, Describe("POST /Bulk", "", "in-flight"), cancellationToken);

        // Act
        var snapshot = ScimAdmission.GetSnapshot(host.Services);
        var (finished, text) = await held.FinishAsync(cancellationToken);
        var afterwards = ScimAdmission.GetSnapshot(host.Services);

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(4, 0, 0, 1, 0), snapshot);
        Assert.True(finished == HttpStatusCode.OK, $"{(int)finished} {text}");
        Assert.Equal(new ScimAdmissionSnapshot(4, 0, 0, 0, 0), afterwards);
    }

    [Fact]
    public async Task GetSnapshot_RequestQueuedBehindTheOnlyPermit_CountsOneWaiting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton(
                new ScimAdmissionOptions
                {
                    Capacity = 1,
                    AllowWaiting = true,

                    // WHY: Long enough that only the returned permit serves the queued entry, and short enough to
                    // end a defect.
                    MaximumWait = TimeSpan.FromMinutes(1),
                }),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var holder = await EnterAsync(host.Services, cancellationToken);
        var sending = SendAsync(host, Describe("POST /Users", "", "queued"), cancellationToken);

        // WHY: The request enters the queue on the server at its own pace, so the snapshot is read until it shows
        // the waiter; the request cannot complete before the holder returns the permit.
        ScimAdmissionSnapshot? snapshot;
        while ((snapshot = ScimAdmission.GetSnapshot(host.Services)) is { Waiting: 0 })
        {
            await Task.Delay(10, cancellationToken);
        }

        // Act
        await holder.DisposeAsync();
        var (status, text) = await ReadAsync(sending, cancellationToken);
        var afterwards = ScimAdmission.GetSnapshot(host.Services);

        // Assert
        Assert.Equal(
            (1, 0, 0, 1),
            (snapshot?.Requests, snapshot?.Workers, snapshot?.SerialReservations, snapshot?.Waiting));

        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
        Assert.Equal((0, 0), (afterwards?.Active, afterwards?.Waiting));
    }

    [Fact]
    public async Task GetSnapshot_HostWithACoordinatorOtherThanTheBuiltInBudget_ReturnsNull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton<IScimAdmissionCoordinator>(probe),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await CreateAsync(host, "first", cancellationToken);

        // Act
        var snapshot = ScimAdmission.GetSnapshot(host.Services);

        // Assert
        Assert.Null(snapshot);
    }

    [Fact]
    public async Task GetSnapshot_SecondHostWhileTheFirstHoldsARequest_ShowsNoOccupancy()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(2) };
        await using var first = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var second = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { ConfigureServices = Capacity(3) },
            cancellationToken);

        var id = await CreateAsync(first, "first", cancellationToken);
        var held = await HoldAsync(first, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);

        // Act
        var ofTheFirst = ScimAdmission.GetSnapshot(first.Services);
        var ofTheSecond = ScimAdmission.GetSnapshot(second.Services);
        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(2, 1, 0, 0, 0), ofTheFirst);
        Assert.Equal(new ScimAdmissionSnapshot(3, 0, 0, 0, 0), ofTheSecond);
        Assert.Equal(HttpStatusCode.OK, finished);
    }
}
