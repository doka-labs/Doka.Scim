using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Runs single-resource operations through the transport-free entry as one configured channel, with a real
///     store and an optional host resolver.
/// </summary>
internal sealed class ScimChannelRig : IAsyncDisposable
{
    internal const string Tenant = "operation";
    internal const string Scheme = "channel";
    internal const string ClientClaim = "azp";

    /// <summary>The fields the test channels may read: userName and title only read, nickName hidden.</summary>
    internal static readonly string[] Read = ["userName", "displayName", "title"];

    /// <summary>The fields the test channels may write.</summary>
    internal static readonly string[] Write = ["displayName"];

    private static readonly ScimResourceCatalog s_catalog = new([ScimIdentityResourceTypes.User]);

    /// <summary>The inventory a channel without a host resolver works on.</summary>
    private static readonly ScimProvisioningScope s_inventory = new(Tenant, "default", "setup");

    private readonly ServiceProvider _channels;
    private readonly ScimAdapterHost _host;

    private ScimChannelRig(
        ScimAdapterHost host,
        ServiceProvider channels,
        ConcurrentQueue<int> events
    )
    {
        _host = host;
        _channels = channels;
        Events = events;
    }

    /// <summary>Gets the event ids the channel services logged.</summary>
    internal ConcurrentQueue<int> Events { get; }

    public async ValueTask DisposeAsync() => await _channels.DisposeAsync();

    /// <summary>Starts the channel services for the host with the given channels and optional host services.</summary>
    internal static ScimChannelRig Start(
        ScimAdapterHost host,
        IEnumerable<ScimChannel> channels,
        Action<IServiceCollection>? configure = null
    )
    {
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        services.AddScimChannels(
            s_catalog,
            builder =>
            {
                builder.ServiceBase = ScimResourceOperationValues.ServiceBase;
                foreach (var channel in channels)
                {
                    builder.Add(channel);
                }
            });

        configure?.Invoke(services);
        var events = new ConcurrentQueue<int>();
        services.AddLogging(logging => logging.AddProvider(new EventLog(events)));

        return new ScimChannelRig(host, services.BuildServiceProvider(), events);
    }

    /// <summary>Declares a SCIM channel for the caller with the client claim of the same id.</summary>
    internal static ScimChannel Channel(
        string id,
        ScimChannelOperations operations,
        IEnumerable<string> read,
        IEnumerable<string> write,
        string? claim = null
    ) => new(
        id,
        ScimChannelKind.Scim,
        operations,
        [ScimChannelCallerMatch.ByScheme(Scheme, ClientClaim, claim ?? id)],
        [new ScimChannelResourceGrant("User", read, write)])
    {
        TenantId = Tenant,
    };

    /// <summary>Gets a caller authenticated by the channel scheme with the client claim.</summary>
    internal static ClaimsPrincipal Caller(
        string client
    ) => new(new ClaimsIdentity([new Claim(ClientClaim, client)], Scheme));

    /// <summary>Stores a user in the inventory of the channels and returns its id.</summary>
    internal async Task<string> CreateAsync(
        string body,
        CancellationToken cancellationToken
    )
    {
        await using var setup = _host.Provider.CreateAsyncScope();
        var created = await setup
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                s_inventory,
                ScimIdentityResourceTypes.User,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), ScimIdentityResourceTypes.User),
                cancellationToken);

        return created
                .Resource
                .GetProperty(ScimAttributeNames.Id)
                .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");
    }

    /// <summary>Reads one attribute of a stored user, or null when it is unassigned.</summary>
    internal async Task<string?> ReadAsync(
        string id,
        string attribute,
        CancellationToken cancellationToken
    )
    {
        await using var read = _host.Provider.CreateAsyncScope();
        var stored = await read
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(s_inventory, ScimIdentityResourceTypes.User, id, cancellationToken);

        return stored is not null && stored.Resource.TryGetProperty(attribute, out var value)
            ? value.GetString()
            : null;
    }

    /// <summary>Reads the enterprise employee number of a stored user, or null when it is unassigned.</summary>
    internal async Task<string?> ReadEmployeeNumberAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var read = _host.Provider.CreateAsyncScope();
        var stored = await read
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(s_inventory, ScimIdentityResourceTypes.User, id, cancellationToken);

        return stored is not null
            && stored.Resource.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out var enterprise)
            && enterprise.TryGetProperty("employeeNumber", out var number)
                ? number.GetString()
                : null;
    }

    /// <summary>
    ///     Runs one operation as the caller, or as the named channel when <paramref name="channelId" /> is set.
    /// </summary>
    internal async Task<ScimResourceOperationOutcome> ExecuteAsync(
        ClaimsPrincipal caller,
        string method,
        string? id,
        string body,
        CancellationToken cancellationToken,
        string? channelId = null,
        ScimConditionFields? conditions = null
    )
    {
        await using var operation = _host.Provider.CreateAsyncScope();
        var context = new ScimOperationContext(caller, new Services(operation.ServiceProvider, _channels), method)
        {
            Catalog = s_catalog,
            ChannelId = channelId,
        };

        var request = new ScimResourceOperationRequest
        {
            Type = ScimIdentityResourceTypes.User,
            Id = id,
            MediaType = "application/scim+json",
            Conditions = conditions ?? ScimConditionFields.None,
            Admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System),
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            ReadSelection = () => (null, null),
            ReadBodyAsync = _ => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(body)),
            ResponseStarted = () => false,
        };

        return await ScimResourceOperation.ExecuteAsync(context, request, cancellationToken);
    }

    /// <summary>Runs one operation and returns the status of its rejection.</summary>
    internal async Task<int> RejectAsync(
        ClaimsPrincipal caller,
        string method,
        string? id,
        string body,
        CancellationToken cancellationToken,
        string? channelId = null
    )
    {
        var failure = await Record.ExceptionAsync(() => ExecuteAsync(
            caller,
            method,
            id,
            body,
            cancellationToken,
            channelId));

        return Assert.IsType<ScimProtocolException>(failure)
            .Status;
    }

    /// <summary>Builds a PATCH request that replaces one attribute with a string value.</summary>
    internal static string Replace(
        string path,
        string value
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"{{path}}","value":"{{value}}"}]}
        """;

    /// <summary>
    ///     Resolves the channel, access and logging services from the rig and every other service from the scope.
    /// </summary>
    private sealed class Services : IServiceProvider
    {
        private readonly ServiceProvider _channels;
        private readonly IServiceProvider _scope;

        internal Services(
            IServiceProvider scope,
            ServiceProvider channels
        )
        {
            _scope = scope;
            _channels = channels;
        }

        public object? GetService(
            Type serviceType
        ) => serviceType == typeof(ScimChannelRegistry)
            || serviceType == typeof(IScimChannelResolver)
            || serviceType == typeof(IScimProvisioningAccessResolver)
            || serviceType == typeof(ILoggerFactory)
                ? _channels.GetService(serviceType)
                : _scope.GetService(serviceType);
    }

    /// <summary>Records the event id of every logged entry.</summary>
    private sealed class EventLog : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<int> _events;

        internal EventLog(
            ConcurrentQueue<int> events
        )
        {
            _events = events;
        }

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public bool IsEnabled(
            LogLevel logLevel
        ) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => _events.Enqueue(eventId.Id);

        public ILogger CreateLogger(
            string categoryName
        ) => this;

        public void Dispose() { }
    }
}
