using System.Runtime.CompilerServices;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimSharedBudgetHttpTests
{
    public static TheoryData<string> DiscoveryRequests =>
    [
        "GET /Schemas",
        "GET /Schemas/{id}",
        "GET /ResourceTypes",
        "GET /ResourceTypes/{id}",
        "GET /ServiceProviderConfig",
    ];

    /// <summary>Discovery requests that end without their document, with their status, detail and scimType.</summary>
    public static TheoryData<string, int, string?, string?> FailedDiscoveryRequests => new()
    {
        { "unknown schema", 404, "Resource not found.", null },
        { "unknown resource type", 404, "Resource not found.", null },
        { "filter", 403, "Filtering discovery resources is forbidden.", null },
        { "method", 405, "Method not allowed.", null },
        { "no access", 404, "Resource not found.", null },
        { "not modified", 304, null, null },
        { "failed precondition", 412, "A request precondition was not met.", null },
    };

    [Theory]
    [MemberData(nameof(DiscoveryRequests))]
    public async Task Discovery_TwoOfThreePermitsHeld_IsAdmitted(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(3),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var first = await EnterAsync(host.Services, cancellationToken);
        await using var second = await EnterAsync(host.Services, cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe(request, "", "arriving"), cancellationToken),
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {text}");
    }

    [Theory]
    [MemberData(nameof(DiscoveryRequests))]
    public async Task Discovery_AllThreePermitsHeld_Returns503(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(3),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var first = await EnterAsync(host.Services, cancellationToken);
        await using var second = await EnterAsync(host.Services, cancellationToken);
        await using var third = await EnterAsync(host.Services, cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe(request, "", "arriving"), cancellationToken),
            cancellationToken);

        // Assert
        AssertOccupied(rejection);
    }

    [Theory]
    [MemberData(nameof(DiscoveryRequests))]
    public async Task Discovery_RejectedWhileTheOnlyPermitIsHeld_AsksNoResolverAndLeavesThePermitToItsHolder(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var asked = new StrongBox<int>();
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1),
            BeforeDiscovery = (_, _) =>
            {
                Interlocked.Increment(ref asked.Value);
                return Task.CompletedTask;
            },
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var holder = await EnterAsync(host.Services, cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe(request, "", "arriving"), cancellationToken),
            cancellationToken);

        var askedWhileRejected = Volatile.Read(ref asked.Value);
        await holder.DisposeAsync();
        await using var free = await EnterAsync(host.Services, cancellationToken);
        var beyond = await Record.ExceptionAsync(async () => await EnterAsync(host.Services, cancellationToken));

        // Assert
        AssertOccupied(rejection);
        Assert.Equal(0, askedWhileRejected);
        var occupied = Assert.IsType<ScimProtocolException>(beyond);
        Assert.Equal(503, occupied.Status);
        Assert.Null(occupied.ScimType);
        Assert.Equal(Occupied, occupied.Message);
    }

    [Theory]
    [MemberData(nameof(FailedDiscoveryRequests))]
    public async Task Discovery_EndingWithoutItsDocument_ReturnsItsPermit(
        string failure,
        int status,
        string? detail,
        string? scimType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (exchange, decorate) = FailingDiscovery(failure, policy);

        // Act
        var (failed, text) = await ReadAsync(
            SendAsync(host, exchange, cancellationToken, decorate: decorate),
            cancellationToken);

        var free = await Record.ExceptionAsync(async () =>
        {
            await using var lease = await EnterAsync(host.Services, cancellationToken);
        });

        policy.BeforeDiscovery = null;
        policy.DeniedDiscovery.Clear();
        var (next, nextText) = await ReadAsync(
            SendAsync(host, Describe("GET /Schemas", "", "next"), cancellationToken),
            cancellationToken);

        // Assert
        Assert.True((int)failed == status, $"{(int)failed} {text}");
        Assert.Equal((detail, scimType), ErrorFields(text));
        Assert.Null(free);
        Assert.True(next == HttpStatusCode.OK, $"{(int)next} {nextText}");
    }

    [Fact]
    public async Task Discovery_FailingResolver_Returns500AndItsPermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (exchange, decorate) = FailingDiscovery("failing resolver", policy);

        // Act
        var (failed, text) = await ReadAsync(
            SendAsync(host, exchange, cancellationToken, decorate: decorate),
            cancellationToken);

        var free = await Record.ExceptionAsync(async () =>
        {
            await using var lease = await EnterAsync(host.Services, cancellationToken);
        });

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed);
        ScimTestExchange.AssertFailureDetail(
            "The request could not be completed.",
            ErrorFields(text)
                .Detail);

        Assert.Null(free);
    }

    [Fact]
    public async Task Discovery_ClientGoneWhileItsRequestHoldsTheOnlyPermit_ReturnsItsPermit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = services => services.AddSingleton(
                new ScimAdmissionOptions
                {
                    Capacity = 1,
                    AllowWaiting = true,

                    // WHY: Long enough that only the returned permit serves the queued entry, and short enough to
                    // end a defect.
                    MaximumWait = TimeSpan.FromMinutes(1),
                }),
            BeforeDiscovery = async (_, callbackCancellationToken) =>
            {
                if (reached.TrySetResult())
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, callbackCancellationToken);
                }
            },
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sending = SendAsync(host, Describe("GET /Schemas", "", "gone"), gone.Token);
        await ScimAdmissionProbe.ReachedAsync(reached.Task.WaitAsync(cancellationToken), sending);

        // Act
        await gone.CancelAsync();
        var aborted = await Record.ExceptionAsync(() => sending);
        var free = await Record.ExceptionAsync(async () =>
        {
            await using var lease = await EnterAsync(host.Services, cancellationToken);
        });

        var (next, text) = await ReadAsync(
            SendAsync(host, Describe("GET /Schemas", "", "next"), cancellationToken),
            cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(aborted, exactMatch: false);
        Assert.Null(free);
        Assert.True(next == HttpStatusCode.OK, $"{(int)next} {text}");
    }

    [Fact]
    public async Task ServiceProviderConfig_AnonymousWhileTheOnlyPermitIsHeld_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var holder = await EnterAsync(host.Services, cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            host.SendAsync(HttpMethod.Get, "/ServiceProviderConfig", cancellationToken, authenticated: false),
            cancellationToken);

        // Assert
        AssertOccupied(rejection);
    }

    [Fact]
    public async Task Schemas_UnauthenticatedWhileTheOnlyPermitIsHeld_IsChallengedBeforeAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var holder = await EnterAsync(host.Services, cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            host.SendAsync(HttpMethod.Get, "/Schemas", cancellationToken, authenticated: false),
            cancellationToken);

        // Assert
        using var error = JsonDocument.Parse(text);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(
            "Authentication required.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task ServiceProviderConfig_AnonymousAfterTheOnlyPermitWasReturned_IsProcessed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = Capabilities(),
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using (await EnterAsync(host.Services, cancellationToken)) { }

        // Act
        var (status, text) = await ReadAsync(
            host.SendAsync(HttpMethod.Get, "/ServiceProviderConfig", cancellationToken, authenticated: false),
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, $"{(int)status} {text}");
    }

    private static (Exchange Exchange, Action<HttpRequestMessage>? Decorate) FailingDiscovery(
        string failure,
        ScimProviderTestPolicy policy
    )
    {
        switch (failure)
        {
            case "unknown schema":
                return (Discovery("/Schemas/urn:example:unknown", ScimDiscoveryEndpoint.Schemas), null);
            case "unknown resource type":
                return (Discovery("/ResourceTypes/Unknown", ScimDiscoveryEndpoint.ResourceTypes), null);
            case "filter":
                return (Discovery("/Schemas?filter=id%20pr", ScimDiscoveryEndpoint.Schemas), null);
            case "method":
                return (
                    Discovery("/ResourceTypes", ScimDiscoveryEndpoint.ResourceTypes) with
                    {
                        Method = HttpMethod.Delete,
                    }, null);
            case "no access":
                policy.DeniedDiscovery.Add(ScimDiscoveryEndpoint.Schemas);
                return (Discovery("/Schemas", ScimDiscoveryEndpoint.Schemas), null);
            case "failing resolver":
                policy.BeforeDiscovery = (_, _) => throw new InvalidOperationException("The resolver failed.");
                return (Discovery("/Schemas", ScimDiscoveryEndpoint.Schemas), null);
            case "not modified":
                return (Discovery("/Schemas", ScimDiscoveryEndpoint.Schemas),
                    request => request.Headers.TryAddWithoutValidation("If-None-Match", "*"));
            case "failed precondition":
                return (Discovery("/Schemas", ScimDiscoveryEndpoint.Schemas),
                    request => request.Headers.TryAddWithoutValidation("If-Match", "\"other\""));
            default:
                throw new ArgumentOutOfRangeException(nameof(failure), failure, null);
        }
    }

    /// <summary>
    /// Reads the detail and the SCIM type of an error body; a body that names no detail yields neither.
    /// </summary>
    private static (string? Detail, string? ScimType) ErrorFields(
        string text
    )
    {
        if (!text.Contains("detail", StringComparison.Ordinal))
        {
            return (null, null);
        }

        using var error = JsonDocument.Parse(text);
        var root = error.RootElement;

        return (root.TryGetProperty("detail", out var detail)
            ? detail.GetString()
            : null, root.TryGetProperty("scimType", out var type)
            ? type.GetString()
            : null);
    }
}
