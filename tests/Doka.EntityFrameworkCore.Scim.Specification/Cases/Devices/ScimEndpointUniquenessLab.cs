using System.Text.Json.Nodes;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using static Doka.EntityFrameworkCore.Scim.Specification.ScimEnterpriseRouting;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// An inventory whose devices resolve to enterprise endpoints, with a device in the standard collection and a sensor
/// collection over the same schema; every device resolves to one shared control endpoint, or, with telemetry, to one
/// shared telemetry endpoint.
/// </summary>
internal sealed class ScimEndpointUniquenessLab : IAsyncDisposable
{
    private const string Extension = ScimSchemaUris.EndpointApplications;
    private readonly CancellationToken _cancellationToken;
    private readonly IServiceScope _initial;

    private readonly ServiceProvider _provider;
    private ScimResourceInput? _input;
    private ScimResourceInput? _sensorInput;

    private ScimEndpointUniquenessLab(
        ServiceProvider provider,
        bool sharedTelemetry,
        CancellationToken cancellationToken
    )
    {
        _provider = provider;
        _cancellationToken = cancellationToken;
        _initial = provider.CreateScope();
        Db = _initial.ServiceProvider.GetRequiredService<Host>();
        Store = _initial.ServiceProvider.GetRequiredService<IScimResourceService>();
        Scope = InTenant(
            "strict-endpoints",
            new Dictionary<bool, string>
            {
                [false] = "control",
                [true] = "telemetry",
            }[sharedTelemetry]);
    }

    internal static ScimResourceTypeDefinition Type => ScimDeviceResourceTypes.Device;

    internal static ScimResourceTypeDefinition Sensor { get; } =
        new("Sensor", "/Sensors", Type.BaseSchema, Type.Extensions);

    private Host Db { get; }

    private IScimResourceService Store { get; }

    private ScimProvisioningScope Scope { get; }

    internal ScimResourceInput Input => _input ?? throw new InvalidOperationException("The lab is not seeded.");

    internal ScimResourceInput SensorInput
        => _sensorInput ?? throw new InvalidOperationException("The lab is not seeded.");

    private string FirstId { get; set; } = string.Empty;

    public async ValueTask DisposeAsync()
    {
        _initial.Dispose();
        await _provider.DisposeAsync();
    }

    /// <summary>Creates the endpoint app and one sensor on the shared endpoint.</summary>
    internal static async Task<ScimEndpointUniquenessLab> StartAsync(
        Action<DbContextOptionsBuilder> configure,
        bool sharedTelemetry,
        CancellationToken cancellationToken
    )
    {
        var routing = new Routing
        {
            Telemetry = sharedTelemetry,
            Shared = true,
        };

        var provider = new ServiceCollection()
            .AddDbContext<Host>(configure)
            .AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing())
            .AddScimResourceStore<Host>()
            .AddSingleton<IScimEnterpriseEndpointResolver>(routing)
            .AddSingleton<IScimEndpointAuthenticationPolicy>(routing)
            .BuildServiceProvider();

        var lab = new ScimEndpointUniquenessLab(provider, sharedTelemetry, cancellationToken);
        await lab.SeedAsync();

        return lab;
    }

    /// <summary>Deletes the seeded sensor, so that its endpoint is free again.</summary>
    internal Task ReleaseAsync() => Store.DeleteAsync(Scope, Sensor, FirstId, null, _cancellationToken);

    /// <summary>
    ///     Creates an endpoint app and a device on the shared endpoint in another tenant; returns the status and the
    ///     SCIM error type of the device creation.
    /// </summary>
    internal async Task<(int Status, string? ScimType)> CreateInAnotherTenantAsync()
    {
        var scope = InTenant("other-endpoints", Scope.SourceId);
        var input = ScimResourceInputValidator.Parse(await DevicePayloadAsync(scope), Type);

        return await CreateAsync(Type, input, scope: scope);
    }

    /// <summary>Creates a device in a request scope of its own; returns the status and the SCIM error type.</summary>
    internal async Task<(int Status, string? ScimType)> CreateAsync(
        ScimResourceTypeDefinition type,
        ScimResourceInput data,
        Task? start = null,
        ScimProvisioningScope? scope = null
    )
    {
        using var lifetime = _provider.CreateScope();
        if (start is not null)
        {
            await start;
        }

        var error = await Record.ExceptionAsync(() => lifetime
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(scope ?? Scope, type, data, _cancellationToken));

        return error switch
        {
            null => (201, null),
            ScimProtocolException protocol => (protocol.Status, protocol.ScimType),
            _ => throw new InvalidOperationException("The creation failed outside the protocol.", error),
        };
    }

    /// <summary>Counts the devices of both collections, the witnesses included.</summary>
    internal Task<int> CountDevicesAsync() => Db
        .Set<ScimResourceRecord>()
        .CountAsync(
            row => row.TenantId == Scope.TenantId
                && row.SourceId == Scope.SourceId
                && row.BaseSchemaId == Type.BaseSchema.Id,
            _cancellationToken);

    private static ScimProvisioningScope InTenant(
        string tenant,
        string source
    ) => new(tenant, source, "owner", serviceBase: new Uri("https://example.org/scim/"));

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync(_cancellationToken);
        var payload = await DevicePayloadAsync(Scope);
        _input = ScimResourceInputValidator.Parse(payload, Type);
        _sensorInput = ScimResourceInputValidator.Parse(payload, Sensor);
        FirstId = Id(await Store.CreateAsync(Scope, Sensor, SensorInput, _cancellationToken));
    }

    /// <summary>Creates an endpoint app in the scope and returns a device body that references it.</summary>
    private async Task<byte[]> DevicePayloadAsync(
        ScimProvisioningScope scope
    )
    {
        var app = ScimDeviceResourceTypes.EndpointApp;
        var appBody = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { app.BaseSchema.Id },
                    applicationName = "owner",
                    applicationType = "deviceControl",
                }),
            app);

        var appId = Id(await Store.CreateAsync(scope, app, appBody, _cancellationToken));

        return JsonSerializer.SerializeToUtf8Bytes(
            new JsonObject
            {
                ["schemas"] = new JsonArray(Type.BaseSchema.Id, Extension),
                ["active"] = true,
                [Extension] = new JsonObject
                {
                    ["applications"] = new JsonArray(new JsonObject { ["value"] = appId }),
                },
            });
    }

    private static string Id(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");
}
