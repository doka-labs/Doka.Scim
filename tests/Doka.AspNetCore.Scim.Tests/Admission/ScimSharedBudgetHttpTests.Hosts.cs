using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimSharedBudgetHttpTests
{
    private const string SecondBasePath = "/second/scim/v2";

    [Theory]
    [InlineData(ScimProviderTestHost.BasePath, SecondBasePath)]
    [InlineData(SecondBasePath, ScimProviderTestHost.BasePath)]
    public async Task Create_ThroughOneRouteGroupWhileARequestOfTheOtherHoldsTheOnlyPermit_Returns503(
        string inFlightBasePath,
        string arrivingBasePath
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            AdditionalBasePaths = [SecondBasePath],
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(
            host,
            policy,
            Describe("PATCH /Users/{id}", id, "in-flight"),
            cancellationToken,
            inFlightBasePath);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe("POST /Users", id, "arriving"), cancellationToken, arrivingBasePath),
            cancellationToken);

        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Assert
        AssertOccupied(rejection);
        Assert.Equal(HttpStatusCode.OK, finished);
    }

    [Theory]
    [InlineData(ScimProviderTestHost.BasePath, SecondBasePath)]
    [InlineData(SecondBasePath, ScimProviderTestHost.BasePath)]
    public async Task Create_ThroughOneRouteGroupAfterARequestOfTheOtherReturnedTheOnlyPermit_IsProcessed(
        string inFlightBasePath,
        string arrivingBasePath
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            AdditionalBasePaths = [SecondBasePath],
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(
            host,
            policy,
            Describe("PATCH /Users/{id}", id, "in-flight"),
            cancellationToken,
            inFlightBasePath);

        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("POST /Users", id, "arriving"), cancellationToken, arrivingBasePath),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, finished);
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
    }

    [Theory]
    [InlineData("other-tenant")]
    [InlineData("other-source")]
    [InlineData("other-client")]
    public async Task List_ByAnotherConnectionWhileARequestOfTheFirstHoldsTheOnlyPermit_Returns503(
        string client
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Connection = Connections,
            ChannelTenants = [ScimProviderTestPolicy.TenantId, "other-tenant"],
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe("GET /Users", id, "arriving"), cancellationToken, client: client),
            cancellationToken);

        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Assert
        AssertOccupied(rejection);
        Assert.Equal(HttpStatusCode.OK, finished);
    }

    [Theory]
    [InlineData("other-tenant", 0)]
    [InlineData("other-source", 0)]
    [InlineData("other-client", 1)]
    public async Task List_ByAnotherConnectionAfterARequestOfTheFirstReturnedTheOnlyPermit_ReturnsItsOwnResources(
        string client,
        int visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Connection = Connections,
            ChannelTenants = [ScimProviderTestPolicy.TenantId, "other-tenant"],
            ConfigureServices = Capacity(1),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);
        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("GET /Users", id, "arriving"), cancellationToken, client: client),
            cancellationToken);

        // Assert
        using var list = JsonDocument.Parse(text);
        Assert.Equal(HttpStatusCode.OK, finished);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            visible,
            list
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Create_OneOfTwoPermitsHeldThroughASeparateServiceScope_IsAdmitted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(2) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var scope = host.Services.CreateAsyncScope();
        await using var lease = await EnterAsync(scope.ServiceProvider, cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("POST /Users", "", "arriving"), cancellationToken),
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
    }

    [Fact]
    public async Task Create_BothPermitsHeldThroughSeparateServiceScopes_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(2) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var firstScope = host.Services.CreateAsyncScope();
        await using var secondScope = host.Services.CreateAsyncScope();
        await using var first = await EnterAsync(firstScope.ServiceProvider, cancellationToken);
        await using var second = await EnterAsync(secondScope.ServiceProvider, cancellationToken);

        // Act
        var rejection = await RejectionAsync(
            SendAsync(host, Describe("POST /Users", "", "arriving"), cancellationToken),
            cancellationToken);

        // Assert
        AssertOccupied(rejection);
    }

    [Fact]
    public async Task Create_WithProviderAndOptionsRegisteredTwiceWhileARequestHoldsTheOnlyPermit_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = RegisteredTwice };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("GET /Users/{id}", id, "in-flight"), cancellationToken);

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
    public async Task Create_WithProviderAndOptionsRegisteredTwiceAfterARequestReturnedTheOnlyPermit_IsProcessed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = RegisteredTwice };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("GET /Users/{id}", id, "in-flight"), cancellationToken);
        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("POST /Users", id, "arriving"), cancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, finished);
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
    }

    [Fact]
    public async Task Create_WithASecondResourceStoreRegisteredWhileARequestHoldsTheOnlyPermit_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = SecondResourceStore };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("GET /Users/{id}", id, "in-flight"), cancellationToken);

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
    public async Task Create_WithASecondResourceStoreRegisteredAfterTheOnlyPermitWasReturned_IsStoredByTheFirst()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = SecondResourceStore };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, "first", cancellationToken);
        var held = await HoldAsync(host, policy, Describe("GET /Users/{id}", id, "in-flight"), cancellationToken);
        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(host, Describe("POST /Users", id, "arriving"), cancellationToken),
            cancellationToken);

        var stored = await host.CountAsync<ScimUser>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, finished);
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");

        // The host counts in the context it registered first, which therefore received both users.
        Assert.Equal(2, stored);
        Assert.Equal(new ScimAdmissionSnapshot(1, 0, 0, 0, 0), ScimAdmission.GetSnapshot(host.Services));
    }

    [Fact]
    public async Task Create_OnASecondHostWhileARequestHoldsTheOnlyPermitOfTheFirst_IsProcessed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ConfigureServices = Capacity(1) };
        await using var first = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await using var second = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { ConfigureServices = Capacity(1) },
            cancellationToken);

        var id = await CreateAsync(first, "first", cancellationToken);
        var held = await HoldAsync(first, policy, Describe("PATCH /Users/{id}", id, "in-flight"), cancellationToken);

        // Act
        var (status, text) = await ReadAsync(
            SendAsync(second, Describe("POST /Users", id, "arriving"), cancellationToken),
            cancellationToken);

        var rejection = await RejectionAsync(
            SendAsync(first, Describe("POST /Users", id, "arriving"), cancellationToken),
            cancellationToken);

        var (finished, _) = await held.FinishAsync(cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.Created, $"{(int)status} {text}");
        AssertOccupied(rejection);
        Assert.Equal(HttpStatusCode.OK, finished);
    }

    [Fact]
    public async Task Create_OnEitherOfTwoHostsWhileEachHoldsItsOnlyPermit_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var firstPolicy = new ScimProviderTestPolicy { ConfigureServices = Capacity(1) };
        var secondPolicy = new ScimProviderTestPolicy { ConfigureServices = Capacity(1) };
        await using var first = await ScimProviderTestHost.StartAsync(firstPolicy, cancellationToken);
        await using var second = await ScimProviderTestHost.StartAsync(secondPolicy, cancellationToken);
        var firstId = await CreateAsync(first, "first", cancellationToken);
        var secondId = await CreateAsync(second, "second", cancellationToken);
        var patch = "PATCH /Users/{id}";
        var firstHeld = await HoldAsync(first, firstPolicy, Describe(patch, firstId, "one"), cancellationToken);
        var secondHeld = await HoldAsync(second, secondPolicy, Describe(patch, secondId, "two"), cancellationToken);

        // Act
        var firstRejection = await RejectionAsync(
            SendAsync(first, Describe("POST /Users", "", "arriving"), cancellationToken),
            cancellationToken);

        var secondRejection = await RejectionAsync(
            SendAsync(second, Describe("POST /Users", "", "arriving"), cancellationToken),
            cancellationToken);

        var (firstFinished, _) = await firstHeld.FinishAsync(cancellationToken);
        var (secondFinished, _) = await secondHeld.FinishAsync(cancellationToken);

        // Assert
        AssertOccupied(firstRejection);
        AssertOccupied(secondRejection);
        Assert.Equal(HttpStatusCode.OK, firstFinished);
        Assert.Equal(HttpStatusCode.OK, secondFinished);
    }

    private static (string TenantId, string SourceId, string ClientId) Connections(
        ClaimsPrincipal caller
    ) => caller.Identity?.Name switch
    {
        "other-tenant" => ("other-tenant", ScimProviderTestPolicy.SourceId, "client"),
        "other-source" => (ScimProviderTestPolicy.TenantId, "other-source", "client"),
        var name => (ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId, name ?? "client"),
    };

    private static void RegisteredTwice(
        IServiceCollection services
    )
    {
        services.AddScimProvider();
        services.AddSingleton(new ScimAdmissionOptions { Capacity = 1 });
        services.AddSingleton(new ScimAdmissionOptions { Capacity = 1 });
    }

    // WHY: A host may register the store for a further context; every service of the provider is added only once,
    // so the store registered first keeps serving and no second budget comes into being.
    private static void SecondResourceStore(
        IServiceCollection services
    )
    {
        services.AddSingleton(new ScimAdmissionOptions { Capacity = 1 });
        services.AddDbContext<SecondContext>(options => options
            .UseSqlite("Data Source=:memory:", provider => provider.UseScim())
            .UseScimStore("Second_"));

        services.AddScimResourceStore<SecondContext>();
    }

    private static async Task<IScimAdmissionLease> EnterAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    ) => await ScimAdmission.EnterAsync(new DefaultHttpContext { RequestServices = services }, cancellationToken);

    private sealed class SecondContext : DbContext
    {
        public SecondContext(
            DbContextOptions<SecondContext> options
        ) : base(options) { }
    }
}
