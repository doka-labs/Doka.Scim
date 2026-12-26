using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// One provider with the identity endpoints and the profile administration on the database of a test case. The
/// principal header names the provisioning source, optionally followed by a slash and the bound connection.
/// </summary>
internal sealed partial class ScimEntraRuleHost : IAsyncDisposable
{
    internal const string GroupDetail = "Group display name conflict.";
    internal const string EmailDetail = "Work email conflict.";

    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";

    private readonly WebApplication _app;
    private readonly HttpClient _client;
    private readonly ConcurrentQueue<Exception> _unexpected;

    private ScimEntraRuleHost(
        WebApplication app,
        HttpClient client,
        ConcurrentQueue<Exception> unexpected
    )
    {
        _app = app;
        _client = client;
        _unexpected = unexpected;
        Overlap = app.Services.GetRequiredService<OverlapGate>();
        Grants = app.Services.GetService<IScimEntraProfileAuthority>() as Authority ?? new Authority();
    }

    private OverlapGate Overlap { get; }

    /// <summary>Gets the registered authority; a host without one returns an instance nothing consults.</summary>
    internal Authority Grants { get; }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAndDisposeAsync();
    }

    internal static ScimProvisioningScope Admin(
        string source
    ) => new("tenant", source, "administrator");

    /// <summary>Starts the provider on a new database, with the profile authority and without queued writes.</summary>
    internal static Task<ScimEntraRuleHost> StartAsync(
        Action<DbContextOptionsBuilder> configure,
        CancellationToken cancellationToken
    ) => StartAsync(configure, Setup.Complete, cancellationToken);

    internal static async Task<ScimEntraRuleHost> StartAsync(
        Action<DbContextOptionsBuilder> configure,
        Setup setup,
        CancellationToken cancellationToken
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        ScimChallengeAuthentication.Register(builder.Services);
        builder.Logging.ClearProviders();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var gate = new OverlapGate();
        builder.Services.AddSingleton(gate);
        builder
            .Services
            .AddDbContext<Host>(options =>
            {
                configure(options);
                options.AddInterceptors(
                    new HoldingSave(gate),
                    new ArrivingTransaction(gate),
                    new ArrivingStatement(gate));
            })
            .AddScimTestTransport()
            .AddScimResourceStore<Host>();

        if (setup != Setup.SecondHostWithoutAuthority)
        {
            builder.Services.AddSingleton<IScimEntraProfileAuthority, Authority>();
        }

        builder.Services.AddSingleton<IScimProvisioningAccessResolver, Access>();
        builder.Services.AddSingleton<IScimDiscoveryAccessResolver, Access>();
        builder.Services.AddScimTestProfileChannels(ScimResourceCatalog.Standard, "tenant", Access.ProfileOf);
        if (setup == Setup.QueuedWrites)
        {
            AddQueuedWrites(builder.Services);
        }

        var app = builder.Build();
        var unexpected = new ConcurrentQueue<Exception>();
        MapEndpoints(app, unexpected, setup == Setup.QueuedWrites);
        if (setup != Setup.SecondHostWithoutAuthority)
        {
            await using var creation = app.Services.CreateAsyncScope();
            await creation
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(cancellationToken);
        }

        await app.StartAsync(cancellationToken);

        // WHY: The client serves one case only and ends with its one in-process server, so no pooled handler is
        // reused.
        // ReSharper disable once ShortLivedHttpClient
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.BaseAddress = new Uri(app.Urls.Single() + "/scim/");

        return new ScimEntraRuleHost(app, client, unexpected);
    }

    private static ClaimsPrincipal Principal(
        string actor
    ) => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, actor)], "fixture"));

    private static void MapEndpoints(
        WebApplication app,
        ConcurrentQueue<Exception> unexpected,
        bool queuedWrites
    )
    {
        app.Use(async (http, next) =>
        {
            var actor = http
                .Request
                .Headers["X-Test-Principal"]
                .ToString();

            http.User = Principal(actor);
            try
            {
                await next();
            }
            catch (Exception failure)
            {
                unexpected.Enqueue(failure);
                throw;
            }
        });

        var routes = app.MapGroup("/scim");
        routes.MapScimIdentities();
        routes.MapScimBulk();
        if (queuedWrites)
        {
            routes.MapScimAsyncResults();
        }
    }

    internal async Task<ScimEntraChange> ChangeAsync(
        ScimProvisioningScope scope,
        string binding,
        long revision,
        bool activate,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = _app.Services.CreateAsyncScope();

        return await lifetime
            .ServiceProvider
            .GetRequiredService<EfScimEntraProfiles<Host>>()
            .ChangeAsync(scope, binding, revision, activate, cancellationToken);
    }

    internal async Task<(bool Active, long Revision)> StateAsync(
        string source,
        string binding,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = _app.Services.CreateAsyncScope();
        var profiles = lifetime.ServiceProvider.GetRequiredService<EfScimEntraProfiles<Host>>();

        return (await profiles.IsActiveAsync(Admin(source), binding, cancellationToken),
            await profiles.GetRevisionAsync(Admin(source), binding, cancellationToken));
    }

    internal async Task<(HttpStatusCode Status, JsonElement Body)> SubmitAsync(
        HttpMethod method,
        string path,
        string? json,
        string actor,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Test-Principal", actor);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");
        }

        using var response = await _client.SendAsync(request, cancellationToken);
        if ((int)response.StatusCode == 500
            && _unexpected.TryDequeue(out var failure))
        {
            throw new InvalidOperationException("The provider request failed.", failure);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        return (response.StatusCode, bytes.Length == 0
            ? default
            : JsonSerializer.Deserialize<JsonElement>(bytes));
    }

    internal async Task<JsonElement> SendAsync(
        HttpMethod method,
        string path,
        string? json,
        HttpStatusCode expected,
        string actor,
        CancellationToken cancellationToken
    )
    {
        var result = await SubmitAsync(method, path, json, actor, cancellationToken);
        if (result.Status != expected)
        {
            throw new InvalidOperationException(method + " " + path + " answered " + result.Status + ".");
        }

        return result.Body;
    }

    internal async Task<string> CreateAsync(
        string path,
        string json,
        string actor,
        CancellationToken cancellationToken
    ) => (await SendAsync(HttpMethod.Post, path, json, HttpStatusCode.Created, actor, cancellationToken))
        .GetProperty("id")
        .GetString()
        ?? throw new InvalidOperationException("The created resource has no id.");

    /// <summary>Arms a hold for the next unit of work that is about to save matching rows.</summary>
    internal Hold Arm(
        Func<DbContext, bool> holds
    ) => Overlap.Arm(holds);

    /// <summary>
    /// Starts <paramref name="holder" />, waits until it is about to save the rows <paramref name="holds" /> names
    /// inside its transaction, starts <paramref name="contender" /> and lets the holder continue once the
    /// contender asks the database for the inventory lock the holder owns.
    /// </summary>
    internal async Task<(TFirst Holder, TSecond Contender)> OverlapAsync<TFirst, TSecond>(
        Func<DbContext, bool> holds,
        Func<Task<TFirst>> holder,
        Func<Task<TSecond>> contender,
        CancellationToken cancellationToken
    )
    {
        var hold = Overlap.Arm(holds);
        var first = Task.Run(holder, cancellationToken);
        try
        {
            await ReachedAsync(hold.Reached, first, cancellationToken);
            var second = Task.Run(contender, cancellationToken);
            await ReachedAsync(hold.Contended, second, cancellationToken);
            hold.Release();

            return (await first, await second);
        }
        finally
        {
            hold.Release();
        }
    }

    /// <summary>Waits for a signal of a running unit and fails when the unit ends without having given it.</summary>
    internal static async Task ReachedAsync(
        Task signal,
        Task unit,
        CancellationToken cancellationToken
    )
    {
        var first = await Task
            .WhenAny(signal, unit)
            .WaitAsync(cancellationToken);

        await first;
        if (first != signal)
        {
            throw new InvalidOperationException("The unit ended without giving its signal.");
        }
    }

    internal static bool SavesBinding(
        DbContext context
    ) => context
        .ChangeTracker
        .Entries<ScimEntraBindingState>()
        .Any(item => item.State == EntityState.Modified);

    internal static bool SavesResource(
        DbContext context
    ) => context
            .ChangeTracker
            .Entries<ScimResourceRecord>()
            .Any(item => item.State != EntityState.Unchanged)
        || context
            .ChangeTracker
            .Entries<ScimAttributeRecord>()
            .Any(item => item.State != EntityState.Unchanged);

    internal static string Group(
        string name,
        params string[] members
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.Group.Id },
            displayName = name,
            members = members
                .Select(value => new { value })
                .ToArray(),
        });

    internal static string User(
        string userName,
        string emails
    ) => $$"""{"schemas":["{{ScimIdentitySchemas.User.Id}}"],"userName":"{{userName}}","emails":{{emails}}}""";

    internal static string Patch(
        string operation,
        string path,
        string value
    ) => $$"""{"schemas":["{{PatchSchema}}"],"Operations":["""
        + $$"""{"op":"{{operation}}","path":"{{path}}","value":{{value}}}]}""";

    /// <summary>The HTTP status, the body status, the SCIM error type and the detail of an error response.</summary>
    internal static (HttpStatusCode Status, string? BodyStatus, string? ScimType, string? Detail) ErrorOf(
        (HttpStatusCode Status, JsonElement Body) result
    )
    {
        var (bodyStatus, scimType, detail) = ErrorBody(result.Body);

        return (result.Status, bodyStatus, scimType, detail);
    }

    /// <summary>The body status, the SCIM error type and the detail of an error body.</summary>
    internal static (string? Status, string? ScimType, string? Detail) ErrorBody(
        JsonElement error
    )
    {
        var scimType = error.TryGetProperty("scimType", out var type)
            ? type.GetString()
            : null;

        return (error
            .GetProperty("status")
            .GetString(), scimType, error
            .GetProperty("detail")
            .GetString());
    }

    /// <summary>The error response the provider answers with the given status, error type and detail.</summary>
    internal static (HttpStatusCode Status, string? BodyStatus, string? ScimType, string? Detail) Error(
        HttpStatusCode status,
        string? scimType,
        string detail
    ) => (status, ((int)status).ToString(CultureInfo.InvariantCulture), scimType, detail);

    /// <summary>
    /// The error a write meets when it breaks the rule with the given detail.
    /// </summary>
    internal static (HttpStatusCode Status, string? BodyStatus, string? ScimType, string? Detail) Conflict(
        string detail
    ) => new Dictionary<string, (HttpStatusCode, string?, string?, string?)>(StringComparer.Ordinal)
    {
        // WHY: A duplicate group name is in use by another resource. Several work addresses are a defect of the
        // submitted resource itself, so that rule answers with the invalid value error.
        [GroupDetail] = Error(HttpStatusCode.Conflict, "uniqueness", GroupDetail),
        [EmailDetail] = Error(HttpStatusCode.BadRequest, "invalidValue", EmailDetail),
    }[detail];
}
