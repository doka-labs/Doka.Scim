using System.IO;
using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests : IAsyncLifetime
{
    private const string Search = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":0}""";
    private const string Users = "Users?count=0";
    private const string Groups = "Groups?count=0";
    private const string PasswordFilter = "password eq \"synthetic\"";
    private const int DefaultBodyLimit = 10 * 1024 * 1024;

    private const string RawSyntheticSearch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":"""
        + """0,"filter":"password eq \"synthetic\""}""";

    private const string RawSampleSearch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":"""
        + """0,"filter":"password eq \"sample\""}""";

    private readonly Access _access = new();
    private readonly List<WebApplication> _apps = [];
    private readonly List<HttpClient> _clients = [];

    private readonly string _db = Path.Combine(
        Path.GetTempPath(),
        "scim-rate-"
        + Guid
            .NewGuid()
            .ToString("N")
        + ".db");

    private readonly QueueProbe _queue = new();
    private readonly Clock _time = new();

    /// <summary>Gets or sets the body limit the next started host maps its SCIM routes with.</summary>
    private int _bodyLimit = DefaultBodyLimit;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients)
        {
            client.Dispose();
        }

        foreach (var app in _apps)
        {
            await app.StopAndDisposeAsync();
        }

        File.Delete(_db);
        File.Delete(_db + "-offline");
    }

    [Fact]
    public void AddScimSearchRate_WeightAboveEveryConfiguredBudget_ThrowsInvalidOperation()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        var options = new ScimSearchRateOptions
        {
            MaximumWeight = 11,
            Weight = (_, _) => 11,
        };

        // Act
        var error = Record.Exception(() => services.AddScimSearchRate(options));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    private Task<HttpClient> StartAsync(
        ScimSearchRateOptions options,
        CancellationToken cancellationToken
    ) => StartAsync(options, null, false, false, cancellationToken);

    private Task<HttpClient> StartAsync(
        ScimSearchRateOptions options,
        Action<IServiceCollection> configure,
        CancellationToken cancellationToken
    ) => StartAsync(options, configure, false, false, cancellationToken);

    private async Task<HttpClient> StartAsync(
        ScimSearchRateOptions options,
        Action<IServiceCollection>? configure,
        bool offline,
        bool groupsFirst,
        CancellationToken cancellationToken
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder
            .Services
            .AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, Authentication>("test", _ => { });

        builder.Services.AddSingleton<IScimProvisioningAccessResolver>(_access);
        builder.Services.AddScimTestChannels(
            new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]),
            caller => caller
                    .Identity
                    ?.Name
                    ?.Split('/')[0]
                    .Split('.')
                    .ElementAtOrDefault(1)
                ?? "tenant",
            "tenant",
            "t1",
            "t2");

        builder.Services.AddSingleton<TimeProvider>(_time);
        builder.Services.AddScimSearchRate(options);
        builder.Services.AddDbContext<HostDb>(db => db
            .UseSqlite(
                "Data Source="
                + (offline
                    ? _db + "-offline"
                    : _db)
                + ";Pooling=False;Default Timeout=0",
                provider => provider.UseScim())
            .UseScimStore("Rate_"));

        builder
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<HostDb>();

        if (!offline)
        {
            DecorateStore(builder.Services, _queue.Observe);
        }

        configure?.Invoke(builder.Services);
        var app = builder.Build();
        _apps.Add(app);
        app.UseAuthentication();
        var routes = app.MapGroup("/scim");
        routes.MapScimDiscovery();
        routes.MapScimIdentities(
            _bodyLimit,
            groupsFirst
                ? [ScimIdentityResourceTypes.Group, ScimIdentityResourceTypes.User]
                : [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

        await using var scope = app.Services.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<HostDb>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        await app.StartAsync(cancellationToken);
        var client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
            BaseAddress = new Uri(app.Urls.Single() + "/scim/"),
        };

        _clients.Add(client);

        return client;
    }

    private static Task<Reply> GetAsync(
        HttpClient client,
        string path,
        string actor,
        CancellationToken cancellationToken
    ) => SendAsync(client, path, actor, null, cancellationToken);

    private static Task<Reply> PostAsync(
        HttpClient client,
        string path,
        string actor,
        string body,
        CancellationToken cancellationToken
    ) => SendAsync(client, path, actor, body, cancellationToken);

    private static async Task<Reply> SendAsync(
        HttpClient client,
        string path,
        string actor,
        string? body,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            body is null
                ? HttpMethod.Get
                : HttpMethod.Post,
            new Uri(path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        }

        using var response = await client.SendAsync(request, cancellationToken);
        var error = (int)response.StatusCode is 400 or 429 or 503
            ? JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))
            : null;

        return new Reply(response.StatusCode, error, response.Headers.CacheControl?.NoStore);
    }

    private static void AssertRejected(
        HttpStatusCode expected,
        Reply reply
    )
    {
        Assert.Equal(expected, reply.Status);
        Assert.NotNull(reply.Error);
        Assert.Null(reply.Error["scimType"]);
        Assert.Equal(((int)expected).ToString(CultureInfo.InvariantCulture), (string?)reply.Error["status"]);
        Assert.True(reply.NoStore);
    }

    private static void AssertUnsupported(
        Reply reply
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.NotNull(reply.Error);
        Assert.Equal("invalidFilter", (string?)reply.Error["scimType"]);
        Assert.Equal("400", (string?)reply.Error["status"]);
    }

    private static string PasswordSearch(
        string filter
    ) => new JsonObject
    {
        ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:SearchRequest"),
        ["count"] = 0,
        ["filter"] = filter,
    }.ToJsonString();

    private static ScimIdentitySearchRequest LocalSearch(
        string actor,
        ScimResourceTypeDefinition type,
        ScimFilter? filter,
        Func<string, string, bool> canRead
    ) => new(
        new ScimProvisioningScope("tenant", "source", actor),
        type,
        filter,
        null,
        false,
        1,
        0,
        true,
        null,
        canRead,
        null);

    private static void DecorateStore(
        IServiceCollection services,
        Func<IScimSearchRateStorage, IScimSearchRateStorage> decorate
    )
    {
        var existing = services.Last(item => item.ServiceType == typeof(IScimSearchRateStorage));
        services.Remove(existing);
        services.AddSingleton(provider => decorate(
            existing.ImplementationFactory is { } factory
                ? (IScimSearchRateStorage)factory(provider)
                : (IScimSearchRateStorage)ActivatorUtilities.CreateInstance(
                    provider,
                    Assert.IsType<Type>(existing.ImplementationType, exactMatch: false))));
    }

    private static void ReplaceStore(
        IServiceCollection services,
        FaultSwitch faults
    ) => DecorateStore(services, storage => new FaultStore(storage, faults));

    private sealed record Reply(
        HttpStatusCode Status,
        JsonNode? Error,
        bool? NoStore
    );
}
