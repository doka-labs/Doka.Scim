using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A SCIM host without its background worker. A case accepts requests over HTTP and runs the passes of as many
///     workers as it needs itself, on a clock and a jitter it sets.
/// </summary>
internal sealed partial class ScimAsyncRetryLab : IAsyncDisposable
{
    private const string Actor = "client";

    /// <summary>The write budget of an attempt on the lab's clock.</summary>
    internal static readonly TimeSpan WriteBudget = TimeSpan.FromSeconds(30);

    private readonly WebApplication _app;
    private readonly ScimTestDatabase _database;

    private ScimAsyncRetryLab(
        ScimTestDatabase database,
        ScimAsyncOptions options
    )
    {
        _database = database;
        Options = options;
        var builder = WebApplication.CreateBuilder();
        ScimChallengeAuthentication.Register(builder.Services);
        builder.Logging.ClearProviders();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSingleton(
            new ScimOperationBudgetOptions
            {
                Read = WriteBudget,
                Write = WriteBudget,
            });

        builder.Services.AddSingleton<IScimAdmissionCoordinator>(
            new ScimLocalAdmission(new ScimAdmissionOptions(), Clock));

        builder.Services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
        builder.Services.AddSingleton<IScimAsyncAuthority>(Authority);
        builder.Services.AddSingleton<IScimProvisioningAccessResolver>(Authority);
        builder.Services.AddSingleton<IScimDiscoveryAccessResolver>(Authority);
        builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
        builder.Services.AddSingleton<IScimResourceMapping<Host>>(Writes);
        builder.Services.AddSingleton(options);
        builder.Services.AddScimProvider();
        RemoveTheWorker(builder.Services);
        builder.Services.AddDbContext<Host>(context => database
            .UseHost(context)
            .AddInterceptors(Statements));

        builder
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<Host>("Retry_");

        _app = builder.Build();
        _app.Use(async (http, next) =>
        {
            http.User = RetryAuthority.Principal(Actor);
            await next();
        });

        var routes = _app.MapGroup("/scim");
        routes.MapScimIdentities();
        routes.MapScimBulk();
        routes.MapScimAsyncResults();
    }

    internal RetryClock Clock { get; } = new();

    internal RetryAuthority Authority { get; } = new();

    internal RetryWrites Writes { get; } = new();

    internal RetryStatements Statements { get; } = new();

    internal ScimAsyncOptions Options { get; }

    /// <summary>The random value of every wait: 0 draws half of a window, a value close to 1 all of it.</summary>
    internal double Jitter { get; set; }

    private HttpClient Client { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAndDisposeAsync();
        Authority.Dispose();
        await _database.DisposeAsync();
    }

    internal static async Task<ScimAsyncRetryLab> StartAsync(
        ScimTestDatabase database,
        ScimAsyncOptions options,
        CancellationToken cancellationToken
    )
    {
        var lab = new ScimAsyncRetryLab(database, options);
        await using (var lifetime = lab._app.Services.CreateAsyncScope())
        {
            await lifetime
                .ServiceProvider
                .GetRequiredService<Host>()
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(cancellationToken);
        }

        await lab._app.StartAsync(cancellationToken);
        lab.Client.BaseAddress = new Uri(lab._app.Urls.Single() + "/scim/");

        return lab;
    }

    /// <summary>
    ///     Creates the executor of one more host on the same store, as a start or a restart does. It runs on the lab's
    ///     clock unless the case gives it one of its own.
    /// </summary>
    internal ScimAsyncExecutor Worker(
        TimeProvider? clock = null
    ) => new(
        _app.Services.GetRequiredService<IServiceScopeFactory>(),
        clock ?? Clock,
        Options,
        new ScimAsyncExecutionHost(
            services => services.GetRequiredService<IScimAdmissionCoordinator>(),
            _ => null,
            MountedCatalogs,
            () => Jitter),
        NullLogger.Instance);

    /// <summary>Accepts the creation of a user and returns its transaction.</summary>
    internal Task<string> AcceptUserAsync(
        string userName,
        CancellationToken cancellationToken,
        string? typedText = null
    ) => AcceptAsync("Users", UserBody(userName, typedText), cancellationToken);

    /// <summary>Accepts a Bulk request of the given operations and returns the transaction of its directory.</summary>
    internal Task<string> AcceptBulkAsync(
        IEnumerable<string> operations,
        CancellationToken cancellationToken,
        int? failOnErrors = null
    ) => AcceptAsync(
        "Bulk",
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"""
        + (failOnErrors is { } errors
            ? FormattableString.Invariant($"\"failOnErrors\":{errors},")
            : string.Empty)
        + "\"Operations\":["
        + string.Join(',', operations)
        + "]}",
        cancellationToken);

    /// <summary>Builds the Bulk replacement of a stored user.</summary>
    internal static string BulkReplacement(
        string id,
        string userName
    ) => $$$"""{"method":"PUT","path":"/Users/{{{id}}}","data":{{{UserBody(userName)}}}}""";

    /// <summary>Builds the Bulk change of the name of a stored user.</summary>
    internal static string BulkRename(
        string id,
        string userName
    ) => $$$"""
        {"method":"PATCH","path":"/Users/{{{id}}}","data":{
        "schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"userName","value":"{{{userName}}}"}]}}
        """;

    /// <summary>Builds the Bulk creation of a user, optionally with the manager another part creates.</summary>
    internal static string BulkUser(
        string userName,
        string? manager = null
    )
    {
        var data = manager is null
            ? UserBody(userName)
            : $$$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"{{{{userName}}}}",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{
            "manager":{"value":"bulkId:{{{{manager}}}}"}}}
            """;

        return $$"""{"method":"POST","path":"/Users","bulkId":"{{userName}}","data":{{data}}}""";
    }

    /// <summary>Reads the status of a completed operation, or null while it is pending.</summary>
    internal async Task<int?> StatusAsync(
        string transaction,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = CreateScope();
        var evidence = await lifetime
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .EvidenceAsync(transaction, RetryAuthority.Scope(Actor), DateTimeOffset.MinValue, cancellationToken);

        return evidence?.Status;
    }

    /// <summary>Marks an operation as claimed the way a version without attempt numbers and due times did.</summary>
    internal async Task ClaimAsAnOlderVersionAsync(
        string transaction,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = CreateScope();
        var claimed = Clock.Now.UtcTicks;
        var rows = await lifetime
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>()
            .Where(row => row.TransactionId == transaction)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(row => row.Started, claimed)
                    .SetProperty(row => row.Attempts, 0)
                    .SetProperty(row => row.NextAttempt, 0L),
                cancellationToken);

        if (rows != 1)
        {
            throw new InvalidOperationException("The accepted operation is gone.");
        }
    }

    /// <summary>Counts the completion events published for an operation.</summary>
    internal async Task<int> EventsAsync(
        string transaction,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = CreateScope();

        return await lifetime
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimSetDelivery>()
            .CountAsync(row => row.Transaction == transaction, cancellationToken);
    }

    /// <summary>Reads the names of the stored users in order.</summary>
    internal async Task<string[]> UserNamesAsync(
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = CreateScope();
        var names = await lifetime
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimUser>()
            .Select(user => user.UserName)
            .ToArrayAsync(cancellationToken);

        return names
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private AsyncServiceScope CreateScope() => _app.Services.CreateAsyncScope();

    /// <summary>Reads the stored state of an operation.</summary>
    internal async Task<ScimAsyncRecord> ReadAsync(
        string transaction,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = CreateScope();

        return await lifetime
                .ServiceProvider
                .GetRequiredService<IScimAsyncStore>()
                .FindAsync(transaction, RetryAuthority.Scope(Actor), cancellationToken)
            ?? throw new InvalidOperationException("The accepted operation is gone.");
    }

    private static string UserBody(
        string userName,
        string? typedText = null
    )
    {
        var typedField = typedText is null
            ? string.Empty
            : $"""
            ,"password":"{typedText}"
            """;

        return $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}"{{typedField}}}
            """;
    }

    private async Task<string> AcceptAsync(
        string target,
        string body,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, target);
        request.Headers.Add("Prefer", "respond-async");
        request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        using var response = await Client.SendAsync(request, cancellationToken);

        return await ScimAsyncAnswers.AcceptedTransactionAsync(response, cancellationToken);
    }

    // WHY: The hosted worker would run passes of its own beside those of the case. Its type is internal to the HTTP
    // package, so it is found by the interface it is registered under and by its name.
    private static void RemoveTheWorker(
        IServiceCollection services
    )
    {
        var worker = services.Single(service => service.ServiceType == typeof(IHostedService)
            && service.ImplementationType?.Name == "ScimAsyncWorker");

        services.Remove(worker);
    }

    private static ScimResourceCatalog?[] MountedCatalogs(
        IServiceProvider services,
        string route,
        string method
    ) => services
        .GetRequiredService<EndpointDataSource>()
        .Endpoints
        .OfType<RouteEndpoint>()
        .Where(endpoint => endpoint.RoutePattern.RawText == route
            && (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()
                    ?.HttpMethods is not { Count: > 0 } methods
                || methods.Contains(method, StringComparer.OrdinalIgnoreCase)))
        .Select(endpoint => endpoint.Metadata.GetMetadata<ScimResourceCatalog>())
        .ToArray();

    internal sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
