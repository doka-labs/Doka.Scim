using Microsoft.AspNetCore.Http;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// An HTTP host whose callers are named by a request header and may run under the Entra compatibility profile; the
/// Entra profile store of the host can be changed by an administrator, a save gate can hold an activation after it
/// checked the inventory, and every executed command can be recorded or followed by a hook.
/// </summary>
internal sealed partial class ScimEntraLab : IAsyncDisposable
{
    private static readonly string[] s_work = ["WORK", "work"];

    private readonly WebApplication _app;
    private readonly CancellationToken _cancellationToken;
    private readonly HttpClient _client;
    private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<Exception> _unexpected = new();

    private ScimEntraLab(
        WebApplication app,
        ActivationGate gate,
        CommandLog log,
        CancellationToken cancellationToken
    )
    {
        _app = app;
        Gate = gate;
        Log = log;
        _cancellationToken = cancellationToken;

        // WHY: The client serves this lab only and ends with its one in-process server, so no pooled handler is
        // reused.
        // ReSharper disable once ShortLivedHttpClient
        _client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>The administrator of the Entra profiles of the identity provider source.</summary>
    internal static ScimProvisioningScope Admin { get; } = new("tenant", "idp", "administrator");

    internal ActivationGate Gate { get; }

    internal CommandLog Log { get; }

    internal Authority ProfileAuthority => _app.Services.GetRequiredService<IScimEntraProfileAuthority>() as Authority
        ?? throw new InvalidOperationException("The profile authority is not the lab authority.");

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAndDisposeAsync();
    }

    internal static async Task<ScimEntraLab> StartAsync(
        Action<DbContextOptionsBuilder> configure,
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

        var gate = new ActivationGate();
        var log = new CommandLog();
        builder
            .Services
            .AddDbContext<Host>(options =>
            {
                configure(options);
                options.AddInterceptors(gate);
                options.LogTo(
                    (eventId, _) => eventId == RelationalEventId.CommandExecuted,
                    data => log.Record(((CommandExecutedEventData)data).Command.CommandText));
            })
            .AddScimTestTransport()
            .AddScimResourceStore<Host>();

        builder.Services.AddSingleton<IScimEntraProfileAuthority, Authority>();
        builder.Services.AddSingleton<IScimProvisioningAccessResolver, Access>();
        builder.Services.AddScimTestProfileChannels(ScimResourceCatalog.Standard, "tenant", Access.ProfileOf);
        builder.Services.AddScoped<IScimResourceMapping<Host>, Mapping>();
        var app = builder.Build();
        var lab = new ScimEntraLab(app, gate, log, cancellationToken);
        app.Use(lab.ResolveCallerAsync);
        app
            .MapGroup("/scim")
            .MapScimIdentities();

        await using (var setup = app.Services.CreateAsyncScope())
        {
            await setup
                .ServiceProvider
                .GetRequiredService<Host>()
                .Database
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(cancellationToken);
        }

        await app.StartAsync(cancellationToken);
        lab._client.BaseAddress = new Uri(app.Urls.Single() + "/scim/");

        return lab;
    }

    /// <summary>The id of a resource the arrangement created under the given name.</summary>
    internal string IdOf(
        string name
    ) => _ids[name];

    /// <summary>Sends a request as the given caller; a server failure is rethrown with its cause.</summary>
    internal async Task<Reply> SendAsync(
        HttpMethod method,
        string path,
        string? json = null,
        string actor = "local"
    )
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Test-Principal", actor);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/scim+json");
        }

        using var response = await _client.SendAsync(request, _cancellationToken);
        if ((int)response.StatusCode == 500
            && _unexpected.TryDequeue(out var failure))
        {
            throw new InvalidOperationException("The provider request failed.", failure);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(_cancellationToken);
        var body = bytes.Length == 0
            ? default
            : JsonSerializer.Deserialize<JsonElement>(bytes);

        return new Reply(response.StatusCode, body);
    }

    /// <summary>Sends a request that must answer with the given status, and remembers the created id.</summary>
    internal async Task ArrangeAsync(
        string name,
        HttpMethod method,
        string path,
        string? json,
        HttpStatusCode expected,
        string actor = "local"
    )
    {
        var reply = await SendAsync(method, path, json, actor);
        if (reply.Status != expected)
        {
            throw new InvalidOperationException("The arrangement step " + name + " answered " + reply.Status + ".");
        }

        if (reply.Body.ValueKind == JsonValueKind.Object
            && reply.Body.TryGetProperty("id", out var id))
        {
            _ids[name] = id.GetString() ?? throw new InvalidOperationException("The resource has no id.");
        }
    }

    /// <summary>Changes an Entra binding in an administration scope of its own.</summary>
    internal async Task<ScimEntraChange> ChangeAsync(
        ScimProvisioningScope scope,
        string binding,
        long revision,
        bool activate
    )
    {
        await using var lifetime = _app.Services.CreateAsyncScope();

        return await lifetime
            .ServiceProvider
            .GetRequiredService<EfScimEntraProfiles<Host>>()
            .ChangeAsync(scope, binding, revision, activate, _cancellationToken);
    }

    /// <summary>Changes an Entra binding; the change must be accepted or rejected as given.</summary>
    private async Task ArrangeChangeAsync(
        string binding,
        long revision,
        bool activate,
        bool accepted = true
    )
    {
        if ((await ChangeAsync(Admin, binding, revision, activate)).Accepted != accepted)
        {
            throw new InvalidOperationException("The change of " + binding + " was not decided as arranged.");
        }
    }

    /// <summary>Runs an action on the Entra profiles of a fresh scope.</summary>
    internal async Task<T> ProfilesAsync<T>(
        Func<EfScimEntraProfiles<Host>, Task<T>> action
    )
    {
        await using var lifetime = _app.Services.CreateAsyncScope();

        return await action(lifetime.ServiceProvider.GetRequiredService<EfScimEntraProfiles<Host>>());
    }

    /// <summary>
    /// Holds an activation after it checked the inventory, sends a conflicting group write as a racing caller while it
    /// is held, and releases it; returns whether the gate held the activation first, its decision and the write status.
    /// </summary>
    internal async Task<(bool GateFirst, bool Accepted, HttpStatusCode Racing)> RaceActivationAsync(
        long expectedRevision
    )
    {
        Gate.Arm();
        var activation = Task.Run(() => ChangeAsync(Admin, "entra", expectedRevision, true), _cancellationToken);
        var ready = await Task
            .WhenAny(Gate.CheckedInventory.Task, activation)
            .WaitAsync(_cancellationToken);

        await ready;
        var racingWrite = SendAsync(HttpMethod.Post, "Groups", Group("STRASSE"), "racing");
        try
        {
            await Gate.RequestReceived.Task.WaitAsync(_cancellationToken);
        }
        finally
        {
            Gate.Release.TrySetResult();
        }

        var change = await activation;
        var racing = await racingWrite;

        return (ready == Gate.CheckedInventory.Task, change.Accepted, racing.Status);
    }

    /// <summary>The journal entries and the mapped effects of a resource.</summary>
    internal async Task<(int Journal, int Effects)> CountWritesAsync(
        string id
    )
    {
        await using var lifetime = _app.Services.CreateAsyncScope();
        var context = lifetime.ServiceProvider.GetRequiredService<Host>();
        var journal = await context
            .Set<ScimJournalEntry>()
            .CountAsync(row => row.ResourceId == id, _cancellationToken);

        var effects = await context
            .Set<Effect>()
            .CountAsync(row => row.ResourceId == id, _cancellationToken);

        return (journal, effects);
    }

    internal async Task<T> WithResourcesAsync<T>(
        Func<IScimResourceService, Task<T>> action
    )
    {
        await using var lifetime = _app.Services.CreateAsyncScope();

        return await action(lifetime.ServiceProvider.GetRequiredService<IScimResourceService>());
    }

    internal static string Group(
        string name
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.Group.Id },
            displayName = name,
        });

    /// <summary>A user with one work email, or with two work emails whose types differ only in case.</summary>
    internal static string User(
        bool two
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.User.Id },
            userName = "demo",
            emails = s_work
                .Take(
                    new Dictionary<bool, int>
                    {
                        [false] = 1,
                        [true] = 2,
                    }[two])
                .Zip(
                    ["first@example.org", "second@example.org"],
                    (type, value) => new
                    {
                        type,
                        value,
                    }),
        });

    private async Task ResolveCallerAsync(
        HttpContext http,
        Func<Task> next
    )
    {
        var actor = http
            .Request
            .Headers["X-Test-Principal"]
            .ToString();

        if (actor == "racing")
        {
            Gate.RequestReceived.TrySetResult();
        }

        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, actor)], "fixture"));
        try
        {
            await next();
        }
        catch (Exception failure)
        {
            _unexpected.Enqueue(failure);
            throw;
        }
    }

    /// <summary>The status and the body of a response.</summary>
    internal sealed record Reply(
        HttpStatusCode Status,
        JsonElement Body
    );
}
