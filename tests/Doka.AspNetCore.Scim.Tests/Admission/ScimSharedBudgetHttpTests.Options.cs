using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimSharedBudgetHttpTests
{
    [Fact]
    public async Task Create_AfterTheRegisteredCapacityGrewWhileTheHostRuns_StillMeetsTheOriginalCapacity()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var registered = new Registered(new ScimAdmissionOptions { Capacity = 1 });
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddTransient(_ => registered.Options),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        registered.Options = new ScimAdmissionOptions { Capacity = 2 };
        var held = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe("POST /Users", id, "arriving"), cancellationToken),
            cancellationToken);

        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Assert
        AssertOccupied(rejection);
        Assert.Equal(HttpStatusCode.OK, finished);
    }

    [Fact]
    public async Task Create_AfterTheRegisteredCapacityShrankWhileTheHostRuns_StillFindsTheOriginalCapacity()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var registered = new Registered(new ScimAdmissionOptions { Capacity = 2 });
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddTransient(_ => registered.Options),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        registered.Options = new ScimAdmissionOptions { Capacity = 1 };
        var held = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("POST /Users", id, "arriving"), cancellationToken),
            cancellationToken);

        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
        Assert.Equal(HttpStatusCode.OK, finished);
    }

    [Fact]
    public async Task Create_AfterWaitingWasEnabledWhileTheHostRuns_IsStillRejectedAtOnceWithoutQueueing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var registered = new Registered(new ScimAdmissionOptions { Capacity = 1 });
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddTransient(_ => registered.Options),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        registered.Options = new ScimAdmissionOptions
        {
            Capacity = 1,
            AllowWaiting = true,

            // WHY: Were the replaced options in force, the request would stay queued long enough to be seen.
            MaximumWait = TimeSpan.FromMinutes(1),
        };

        var held = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);

        // Act
        var sending = SendAsync(host, Describe("POST /Users", id, "arriving"), cancellationToken);
        var queued = 0;

        // WHY: A rejected request completes at once; a queued one stays visible in the snapshot until the permit
        // is returned, so one of the two ends this loop whatever the machine does.
        while (!sending.IsCompleted
            && queued == 0)
        {
            queued = ScimAdmission.GetSnapshot(host.Services)
                    ?.Waiting
                ?? 0;

            await Task.Yield();
        }

        var whileHeld = ScimAdmission.GetSnapshot(host.Services);
        var (finished, _) = await held.FinishAsync(cancellationToken);
        var rejection = await RejectionAsync(sending, cancellationToken);

        // Assert
        Assert.Equal(0, queued);
        Assert.Equal(new ScimAdmissionSnapshot(1, 1, 0, 0, 0), whileHeld);
        AssertOccupied(rejection);
        Assert.Equal(HttpStatusCode.OK, finished);
    }

    [Fact]
    public async Task Create_OptionsReplacedBeforeTheFirstAdmissionAndOneOfTheirTwoPermitsHeld_IsAdmitted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var registered = new Registered(new ScimAdmissionOptions { Capacity = 1 });
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddTransient(_ => registered.Options),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        registered.Options = new ScimAdmissionOptions { Capacity = 2 };
        await using var first = await EnterAsync(host.Services, cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("POST /Users", "", "arriving"), cancellationToken),
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
        Assert.Equal(new ScimAdmissionSnapshot(2, 1, 0, 0, 0), ScimAdmission.GetSnapshot(host.Services));
    }

    [Fact]
    public async Task Create_OptionsReplacedBeforeTheFirstAdmissionAndBothOfTheirPermitsHeld_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var registered = new Registered(new ScimAdmissionOptions { Capacity = 1 });
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddTransient(_ => registered.Options),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        registered.Options = new ScimAdmissionOptions { Capacity = 2 };
        await using var first = await EnterAsync(host.Services, cancellationToken);
        await using var second = await EnterAsync(host.Services, cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe("POST /Users", "", "arriving"), cancellationToken),
            cancellationToken);

        // Assert
        AssertOccupied(rejection);
    }

    /// <summary>The options a host hands out on every lookup, replaceable while it runs.</summary>
    private sealed class Registered
    {
        private ScimAdmissionOptions _options;

        internal Registered(
            ScimAdmissionOptions options
        )
        {
            _options = options;
        }

        internal ScimAdmissionOptions Options
        {
            get => Volatile.Read(ref _options);
            set => Volatile.Write(ref _options, value);
        }
    }
}
