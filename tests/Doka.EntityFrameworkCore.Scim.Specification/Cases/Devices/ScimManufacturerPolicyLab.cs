using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.Http;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// An HTTP host with device and sensor collections over one schema, whose sources are named by a request header; the
/// provider services that key the IRK uniqueness and manufacturer target mappings are registered, and every response
/// body and every unhandled failure is recorded.
/// </summary>
internal sealed partial class ScimManufacturerPolicyLab : IAsyncDisposable
{
    internal const string Ble = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";
    private const string Dpp = "urn:ietf:params:scim:schemas:extension:dpp:2.0:Device";
    private const string Pairing = "urn:ietf:params:scim:schemas:extension:pairingNull:2.0:Device";
    internal const string JustWorks = "urn:ietf:params:scim:schemas:extension:pairingJustWorks:2.0:Device";
    internal const string Mac = "C2:00:00:00:00:AF";
    internal const string Irk = "AFCDEFFEDCBA9876543210ABCDEF0123";

    /// <summary>A second tenant whose callers have their own inventory.</summary>
    internal const string OtherTenant = "other-tenant";

    private const string TenantHeader = "X-Tenant";
    private const string TenantClaim = "tenant";
    internal const string TypedSource = "ble-address-check";
    internal const string DefaultSource = "ble-default";

    internal static readonly string[] AdvertisingAddresses = ["02:11:22:33:44:55", "02:11:22:33:44:66"];

    private static readonly string[] s_patch = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];
    private static readonly string[] s_pairing = [Pairing];
    private static readonly string[] s_versions = ["5.4"];
    private readonly AsyncServiceScope _admin;

    private readonly WebApplication _app;
    private readonly CancellationToken _cancellationToken;
    private readonly HttpClient _client;
    private readonly ConcurrentQueue<string> _failures = new();
    private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _wires = new();

    private ScimManufacturerPolicyLab(
        WebApplication app,
        CancellationToken cancellationToken
    )
    {
        _app = app;
        _cancellationToken = cancellationToken;
        _admin = app.Services.CreateAsyncScope();
        Db = _admin.ServiceProvider.GetRequiredService<Host>();
        Manager = _admin.ServiceProvider.GetRequiredService<EfScimStore<Host>>();
        Search = _admin.ServiceProvider.GetRequiredService<IScimIdentitySearch>();

        // WHY: The client serves this lab only and ends with its one in-process server, so no pooled handler is
        // reused.
        // ReSharper disable once ShortLivedHttpClient
        _client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static ScimResourceTypeDefinition Standard => ScimDeviceResourceTypes.Device;

    private static ScimResourceTypeDefinition Sensor { get; } = new(
        "Sensor",
        "/Sensors",
        Standard.BaseSchema,
        Standard.Extensions);

    internal static ScimProvisioningScope TypedScope { get; } = new("tenant", TypedSource, "device-provisioner");

    internal static ScimProvisioningScope DefaultScope { get; } = new("tenant", DefaultSource, "device-provisioner");

    internal Host Db { get; }

    private EfScimStore<Host> Manager { get; }

    private IScimIdentitySearch Search { get; }

    /// <summary>The unhandled failures the host met, one entry per exception in each chain.</summary>
    internal IReadOnlyCollection<string> Failures => _failures;

    /// <summary>Every log entry of the host with its exception.</summary>
    internal IReadOnlyCollection<string> Logs => _app.Services.GetRequiredService<LogRecorder>()
        .Entries;

    /// <summary>Every response body the host sent.</summary>
    internal IReadOnlyCollection<string> Wires => _wires;

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _admin.DisposeAsync();
        await _app.StopAndDisposeAsync();
    }

    internal static async Task<ScimManufacturerPolicyLab> StartAsync(
        Action<DbContextOptionsBuilder> configure,
        bool withHostCodec,
        Action<DbConnection, DbContextOptionsBuilder> configureShared,
        CancellationToken cancellationToken,
        bool withIndexKeys = true
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        ScimChallengeAuthentication.Register(builder.Services);
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var log = new LogRecorder();
        builder
            .Logging
            .ClearProviders()
            .AddProvider(log);

        builder.Services.AddSingleton(log);
        builder.Services.AddDataProtection();
        if (withHostCodec)
        {
            builder.Services.AddSingleton<IScimManufacturerIrkCodec>(new Codec());
        }

        if (withIndexKeys)
        {
            builder.Services.AddScimProvider();
        }

        builder.Services.AddSingleton<IScimProvisioningAccessResolver, Access>();
        builder.Services.AddScimTestChannels(
            new ScimResourceCatalog([Standard, Sensor]),
            caller => caller.FindFirst(TenantClaim)
                ?.Value,
            "tenant",
            OtherTenant);

        builder.Services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        builder.Services.AddDbContext<Host>(configure);
        builder
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<Host>();

        builder.Services.AddScoped<IScimResourceMapping<Host>>(_ => new BoundMapping<Host>("with-target"));
        builder.Services.AddScoped(_ => new BoundMapping<Shared>("with-shared-target"));
        builder.Services.AddScimSharedTransactionMapping<Host, Shared, BoundMapping<Shared>>((_, connection, options)
            => configureShared(connection, options));

        builder.Services.AddScoped<IScimResourceMapping<Host>, Independent>();
        var app = builder.Build();
        var lab = new ScimManufacturerPolicyLab(app, cancellationToken);
        app.Use(lab.RecordFailuresAsync);
        app
            .MapGroup("/scim")
            .MapScimIdentities(resourceTypes: [Standard, Sensor]);

        await lab
            .Db
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        await app.StartAsync(cancellationToken);
        lab._client.BaseAddress = new Uri(app.Urls.Single() + "/scim/");

        return lab;
    }

    /// <summary>The id of a device the arrangement created under the given name.</summary>
    internal string IdOf(
        string name
    ) => _ids[name];

    /// <summary>
    ///     Sends a request as the given source of the given tenant and returns the status, the id and the SCIM error
    ///     type.
    /// </summary>
    internal async Task<Reply> SendAsync(
        HttpMethod method,
        object? body = null,
        string? id = null,
        string source = "network",
        string collection = "Devices",
        string tenant = "tenant"
    )
    {
        var path = id is null
            ? collection
            : collection + "/" + id;

        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Add("X-Source", source);
        request.Headers.Add(TenantHeader, tenant);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/scim+json");
        }

        using var response = await _client.SendAsync(request, _cancellationToken);
        var wire = await response.Content.ReadAsStringAsync(_cancellationToken);
        _wires.Enqueue(wire);
        if (wire.Length == 0)
        {
            return new Reply(response.StatusCode, string.Empty, null);
        }

        using var json = JsonDocument.Parse(wire);
        var root = json.RootElement;
        var resourceId = root.TryGetProperty("id", out var item)
            ? item.GetString()
            : null;

        var error = root.TryGetProperty("scimType", out var type)
            ? type.GetString()
            : null;

        return new Reply(response.StatusCode, resourceId ?? string.Empty, error);
    }

    /// <summary>Posts a device and remembers its id under the given name; the post must succeed.</summary>
    internal async Task<string> CreateAsync(
        string name,
        object body,
        string source = "network",
        string collection = "Devices"
    )
    {
        var reply = await SendAsync(HttpMethod.Post, body, source: source, collection: collection);
        if (reply.Status != HttpStatusCode.Created)
        {
            throw new InvalidOperationException("The device " + name + " was not created.");
        }

        _ids[name] = reply.Id;

        return reply.Id;
    }

    /// <summary>Patches a device as the given source.</summary>
    internal Task<Reply> PatchAsync(
        string id,
        string source,
        params object[] operations
    ) => SendAsync(
        HttpMethod.Patch,
        new
        {
            schemas = s_patch,
            Operations = operations,
        },
        id,
        source);

    internal async Task<ScimResourceSnapshot> ReadAsync(
        ScimProvisioningScope scope,
        string id
    ) => await Manager.GetAsync(scope, Standard, id, _cancellationToken)
        ?? throw new InvalidOperationException("The device is missing.");

    internal Task<int> CountJournalAsync() => Db
        .Set<ScimJournalEntry>()
        .CountAsync(_cancellationToken);

    /// <summary>Searches the devices of the default source.</summary>
    internal Task<ScimIdentityPage> SearchAsync(
        ScimIdentitySearchRequest request
    ) => Search.SearchAsync(request, _cancellationToken);

    /// <summary>A device search in the default source.</summary>
    internal static ScimIdentitySearchRequest DefaultRequest(
        string? filter,
        string sort,
        bool descending,
        int count
    )
    {
        ScimFilter? parsed = null;
        if (filter is not null
            && !ScimFilterParser.TryParse(filter, out parsed, out _))
        {
            throw new InvalidOperationException("The filter does not parse.");
        }

        return new ScimIdentitySearchRequest(
            DefaultScope,
            Standard,
            parsed,
            sort,
            descending,
            1,
            count,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true);
    }

    internal static Dictionary<string, object> Bluetooth(
        string address,
        bool random = false,
        string? irk = null
    )
    {
        var values = new Dictionary<string, object>
        {
            ["deviceMacAddress"] = address,
            ["isRandom"] = random,
            ["versionSupport"] = s_versions,
            ["pairingMethods"] = s_pairing,
            [Pairing] = new(),
        };

        if (irk is not null)
        {
            values["irk"] = irk;
        }

        return DeviceBody(Ble, values);
    }

    /// <summary>A Bluetooth device that does not state whether its address is random.</summary>
    internal static Dictionary<string, object> BluetoothWithoutRandomFlag(
        string address
    ) => DeviceBody(
        Ble,
        new Dictionary<string, object>
        {
            ["deviceMacAddress"] = address,
            ["versionSupport"] = s_versions,
            ["pairingMethods"] = s_pairing,
            [Pairing] = new(),
        });

    /// <summary>A Bluetooth device that pairs with Just Works and leaves the key of that method unassigned.</summary>
    internal static Dictionary<string, object> JustWorksMarker() => DeviceBody(
        Ble,
        new Dictionary<string, object>
        {
            ["deviceMacAddress"] = "C2:00:00:00:00:B2",
            ["versionSupport"] = s_versions,
            ["pairingMethods"] = new[] { JustWorks },
            [JustWorks] = new { key = (int?)null },
        });

    internal static Dictionary<string, object> Wifi(
        string? address
    )
    {
        var values = new Dictionary<string, object>
        {
            ["bootstrapKey"] = "MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgADURzxmttZoIRIPWGoQMV00XHWCAQIhXruVWOz0NjlkIA=",
            ["dppVersion"] = 2,
        };

        if (address is not null)
        {
            values["deviceMacAddress"] = address;
        }

        return DeviceBody(Dpp, values);
    }

    private static Dictionary<string, object> DeviceBody(
        string schema,
        Dictionary<string, object> values
    ) => new()
    {
        ["schemas"] = new[] { ScimDeviceSchemas.Device.Id, schema },
        ["active"] = true,
        [schema] = values,
    };

    private async Task RecordFailuresAsync(
        HttpContext http,
        Func<Task> next
    )
    {
        http.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim(
                        ClaimTypes.Name,
                        http
                            .Request
                            .Headers["X-Source"]
                            .ToString()),
                    new Claim(
                        TenantClaim,
                        http
                            .Request
                            .Headers[TenantHeader]
                            .ToString()),
                ],
                "fixture"));

        try
        {
            await next();
        }
        catch (Exception exception)
        {
            for (var failure = exception; failure is not null; failure = failure.InnerException)
            {
                _failures.Enqueue(
                    failure.GetType()
                        .Name
                    + "/"
                    + (failure as DbException)?.SqlState
                    + "/"
                    + failure.TargetSite?.Name);
            }

            throw;
        }
    }

    /// <summary>The status, the id and the SCIM error type of a response.</summary>
    internal sealed record Reply(
        HttpStatusCode Status,
        string Id,
        string? Error
    );
}
