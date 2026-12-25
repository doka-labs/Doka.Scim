using Doka.AspNetCore.Scim.Bulk;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedAdmissionSpecification<TServer>
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";
    private const string Unavailable = "The SCIM operation capacity could not be confirmed.";

    [Theory]
    [DatabaseLines]
    public async Task PostUser_CoordinationStoreUnreachable_Returns503AndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var app = await StartHostAsync(database, outage, cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = Client(app);
        var coordinator = app.Services.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await coordinator.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);

        // Act
        outage.Begin();
        using var response = await PostUserAsync(client, "outage", cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        outage.End();
        var stored = await ResourceCountAsync(app, cancellationToken);
        var outstanding = await coordinator.GetOutstandingAsync(cancellationToken);
        using var afterRecovery = await PostUserAsync(client, "recovered", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertError(error.RootElement, "503", Unavailable);
        Assert.Null(response.Headers.RetryAfter);
        Assert.Equal(0, stored);
        Assert.Empty(outstanding);
        Assert.Equal(HttpStatusCode.Created, afterRecovery.StatusCode);
    }

    [Theory]
    [DatabaseLines]
    public async Task PostUser_PermitHeldByAnotherNodeThroughAnOutage_Returns503AfterRecoveryAndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var app = await StartHostAsync(database, outage, cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = Client(app);
        await using var other = BuildNode(database);
        var holder = other.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await holder.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);
        var held = await holder.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        outage.Begin();
        using var duringOutage = await PostUserAsync(client, "outage", cancellationToken);
        using var unavailable = JsonDocument.Parse(await duringOutage.Content.ReadAsByteArrayAsync(cancellationToken));
        outage.End();

        // Act
        using var response = await PostUserAsync(client, "occupied", cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        var stored = await ResourceCountAsync(app, cancellationToken);
        var outstanding = await holder.GetOutstandingAsync(cancellationToken);
        await held.DisposeAsync();
        using var afterRelease = await PostUserAsync(client, "released", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, duringOutage.StatusCode);
        AssertError(unavailable.RootElement, "503", Unavailable);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        AssertError(error.RootElement, "503", Occupied);
        Assert.Null(response.Headers.RetryAfter);
        Assert.Equal(0, stored);
        Assert.Single(outstanding);
        Assert.Equal(HttpStatusCode.Created, afterRelease.StatusCode);
    }

    [Theory]
    [DatabaseLines]
    public async Task PostUser_PermitCannotBeReturnedAfterTheWrite_Returns201AndKeepsThePermitUntilRecovery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var app = await StartHostAsync(database, outage, cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = Client(app);
        var coordinator = app.Services.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await coordinator.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);

        // Act
        outage.BeginAfterNextUpdate();
        using var response = await PostUserAsync(client, "written", cancellationToken);
        outage.End();
        var stored = await ResourceCountAsync(app, cancellationToken);
        var outstanding = await coordinator.GetOutstandingAsync(cancellationToken);
        using var occupied = await PostUserAsync(client, "occupied", cancellationToken);
        using var error = JsonDocument.Parse(await occupied.Content.ReadAsByteArrayAsync(cancellationToken));
        var recovered = await coordinator.RecoverAsync(
            outstanding.Single()
                .Id,
            (_, _) => Task.FromResult(true),
            cancellationToken);

        using var afterRecovery = await PostUserAsync(client, "recovered", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, stored);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, occupied.StatusCode);
        AssertError(error.RootElement, "503", Occupied);
        Assert.True(recovered);
        Assert.Equal(HttpStatusCode.Created, afterRecovery.StatusCode);
    }

    private static void AssertError(
        JsonElement error,
        string status,
        string detail
    )
    {
        Assert.Equal(
            status,
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            detail,
            error
                .GetProperty("detail")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
    }

    private static Task<HttpResponseMessage> PostUserAsync(
        HttpClient client,
        string userName,
        CancellationToken cancellationToken
    ) => client.PostAsync(
        "Users",
        new StringContent(
            $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}"}""",
            Encoding.UTF8,
            "application/scim+json"),
        cancellationToken);

    private static async Task<int> ResourceCountAsync(
        WebApplication app,
        CancellationToken cancellationToken
    )
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Context>();

        return await db
                .Set<ScimResourceRecord>()
                .CountAsync(cancellationToken)
            + await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken);
    }

    // WHY: The client serves one case only and ends with its one in-process server, so no pooled handler is reused.
    private static HttpClient Client(
        WebApplication app
    ) => new() { BaseAddress = new Uri(app.Urls.Single() + "/scim/") };

    /// <summary>Starts a provider host that stores users in the database and shares its admission through it.</summary>
    private static async Task<WebApplication> StartHostAsync(
        ScimTestDatabase database,
        ScimAdmissionOutage outage,
        CancellationToken cancellationToken,
        bool reserveSerialBulk = false
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        ScimChallengeAuthentication.Register(builder.Services);
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection();
        var access = new Access();
        builder.Services.AddSingleton<IScimProvisioningAccessResolver>(access);
        builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(access);
        builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
        builder.Services.AddSingleton(new ScimBulkOptions { ReserveSerialRequest = reserveSerialBulk });
        builder.Services.AddDbContext<Context>(options =>
        {
            database.UseHost(options);
            options
                .UseScimStore("Admission_")
                .AddInterceptors(outage);
        });

        builder
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<Context>();

        builder.Services.AddScimSharedAdmission<Context>();
        var app = builder.Build();
        app.Use(async (http, next) =>
        {
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "host"));
            await next();
        });

        var routes = app.MapGroup("/scim");
        routes.MapScimBulk();
        routes.MapScimIdentities();

        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope
                .ServiceProvider
                .GetRequiredService<Context>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        await app.StartAsync(cancellationToken);

        return app;
    }

    private sealed class Access : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
    {
        private static Uri Service => new("https://admission.example/scim");

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "tenant",
                "source",
                Service,
                _ => true,
                (_, _) => true,
                resourceTypes: ScimResourceCatalog.Standard.ResourceTypes));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope("tenant", "source", "fixture"),
                Service,
                _ => true,
                (_, _) => true,
                (_, _) => true));
    }
}
