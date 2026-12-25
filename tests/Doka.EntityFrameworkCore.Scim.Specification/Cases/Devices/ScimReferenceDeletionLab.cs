using System.Text.Json.Nodes;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using static Doka.EntityFrameworkCore.Scim.Specification.ScimEnterpriseRouting;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Two endpoint apps and two devices that reference them, one of which references only the first app; with a custom
/// collection the devices live in a sensor collection and a second device type can join later.
/// </summary>
internal sealed class ScimReferenceDeletionLab : IAsyncDisposable
{
    private const string Extension = ScimSchemaUris.EndpointApplications;
    private readonly CancellationToken _cancellationToken;

    private readonly ServiceProvider _provider;
    private readonly Routing _routing;
    private readonly IServiceScope _setup;

    private ScimReferenceDeletionLab(
        ServiceProvider provider,
        Routing routing,
        bool custom,
        CancellationToken cancellationToken
    )
    {
        _provider = provider;
        _routing = routing;
        _cancellationToken = cancellationToken;
        _setup = provider.CreateScope();
        Store = _setup.ServiceProvider.GetRequiredService<IScimResourceService>();
        var standardApp = ScimDeviceResourceTypes.EndpointApp;
        App = new Dictionary<bool, ScimResourceTypeDefinition>
        {
            [false] = standardApp,
            [true] = new(standardApp.Name, "/Control:Apps", standardApp.BaseSchema, standardApp.Extensions),
        }[custom];

        Type = new Dictionary<bool, ScimResourceTypeDefinition>
        {
            [false] = Standard,
            [true] = new("Sensor", "/Sensors", Standard.BaseSchema, Standard.Extensions),
        }[custom];

        var catalog = new ScimResourceCatalog(
            new Dictionary<bool, ScimResourceTypeDefinition[]>
            {
                [false] = [App, Standard],
                [true] = [App, Type, Standard],
            }[custom]);

        Scope = new ScimProvisioningScope("tenant", "idp", "owner", serviceBase: new Uri("https://example.org/scim/"))
            .WithReferenceCatalog(catalog);
    }

    internal static ScimResourceTypeDefinition Standard => ScimDeviceResourceTypes.Device;

    private IScimResourceService Store { get; }

    internal ScimResourceTypeDefinition App { get; }

    /// <summary>The collection of the seeded devices.</summary>
    internal ScimResourceTypeDefinition Type { get; }

    private ScimProvisioningScope Scope { get; }

    /// <summary>The app whose deletion is under test.</summary>
    internal string A { get; private set; } = string.Empty;

    internal string B { get; private set; } = string.Empty;

    /// <summary>The device that references both apps.</summary>
    internal string Retained { get; private set; } = string.Empty;

    /// <summary>The device that references only the app under test.</summary>
    private string Single { get; set; } = string.Empty;

    /// <summary>A device of the standard type that references both apps, beside the sensors.</summary>
    internal string Other { get; private set; } = string.Empty;

    /// <summary>Gets a context of the lab database outside every request scope.</summary>
    internal DbContext Observer => _setup.ServiceProvider.GetRequiredService<Host>();

    public async ValueTask DisposeAsync()
    {
        _setup.Dispose();
        await _provider.DisposeAsync();
    }

    internal static async Task<ScimReferenceDeletionLab> StartAsync(
        Action<DbContextOptionsBuilder> configure,
        bool custom,
        CancellationToken cancellationToken
    )
    {
        var routing = new Routing();
        var provider = new ServiceCollection()
            .AddDbContext<Host>(configure)
            .AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing())
            .AddScimResourceStore<Host>()
            .AddSingleton<IScimEndpointAuthenticationPolicy>(routing)
            .AddSingleton<IScimEnterpriseEndpointResolver>(routing)
            .AddSingleton<IScimEnterpriseReferenceDeletion>(routing)
            .BuildServiceProvider();

        var lab = new ScimReferenceDeletionLab(provider, routing, custom, cancellationToken);
        await lab.SeedAsync();

        return lab;
    }

    internal void Restrict() => _routing.Disposition = ScimEnterpriseReferenceDisposition.Restrict;

    internal void Clean() => _routing.Disposition = ScimEnterpriseReferenceDisposition.Clean;

    internal void AuthorizeCleanup() => _routing.AllowCleanup = true;

    /// <summary>Lets the cleanup see a catalog without the sensor collection.</summary>
    internal void NarrowTheCleanupCatalog() => _routing.CleanupCatalog = new ScimResourceCatalog([App, Standard]);

    /// <summary>Denies the cleanup of the device that the store corrects second, in ordinal id order.</summary>
    internal void DenyTheSecondDevice()
        => _routing.DeniedDevice = new[] { Retained, Other }.Max(StringComparer.Ordinal);

    /// <summary>Authorizes the cleanup and removes the device whose only app is the one under test.</summary>
    internal async Task ArrangeCleanableAsync()
    {
        Clean();
        AuthorizeCleanup();
        await Store.DeleteAsync(Scope, Type, Single, null, _cancellationToken);
    }

    /// <summary>Adds a device of the standard type that references both apps.</summary>
    internal async Task ArrangeOtherAsync() => Other = await MakeDeviceAsync(Standard, A, B);

    /// <summary>Deletes the app under test in a request scope of its own and returns the HTTP status.</summary>
    internal Task<int> AttemptDeleteAsync() => AttemptDeleteAsync(A);

    /// <summary>Deletes the app in a request scope of its own and returns the HTTP status.</summary>
    internal async Task<int> AttemptDeleteAsync(
        string app
    )
    {
        using var lifetime = _provider.CreateScope();
        var error = await Record.ExceptionAsync(() => lifetime
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .DeleteAsync(Scope, App, app, null, _cancellationToken));

        return error switch
        {
            null => 204,
            ScimProtocolException protocol => protocol.Status,
            _ => throw new InvalidOperationException("The deletion failed outside the protocol.", error),
        };
    }

    internal async Task<ScimResourceSnapshot?> ReadAsync(
        ScimResourceTypeDefinition type,
        string id
    )
    {
        using var observer = _provider.CreateScope();

        return await observer
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(Scope, type, id, _cancellationToken);
    }

    internal async Task<ScimResourceSnapshot> ReadDeviceAsync(
        ScimResourceTypeDefinition type,
        string id
    ) => await ReadAsync(type, id) ?? throw new InvalidOperationException("The device is missing.");

    /// <summary>The ids of the apps a device references.</summary>
    internal static string?[] Applications(
        ScimResourceSnapshot device
    ) => device
        .Resource
        .GetProperty(Extension)
        .GetProperty("applications")
        .EnumerateArray()
        .Select(entry => entry
            .GetProperty("value")
            .GetString())

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>The canonical references of the apps a device references.</summary>
    internal static string?[] References(
        ScimResourceSnapshot device
    ) => device
        .Resource
        .GetProperty(Extension)
        .GetProperty("applications")
        .EnumerateArray()
        .Select(entry => entry
            .GetProperty("$ref")
            .GetString())

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Whether the journal holds a revision after the first for one of the given resources.</summary>
    internal async Task<bool> HasLaterRevisionAsync(
        params string[] ids
    )
    {
        using var observer = _provider.CreateScope();

        return await observer
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimJournalEntry>()
            .AnyAsync(entry => ids.Contains(entry.ResourceId) && entry.Revision > 1, _cancellationToken);
    }

    internal async Task<string> ReadJournalOperationAsync(
        string id,
        long revision
    )
    {
        using var observer = _provider.CreateScope();
        var entry = await observer
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .SingleAsync(item => item.ResourceId == id && item.Revision == revision, _cancellationToken);

        return entry.Operation;
    }

    private async Task SeedAsync()
    {
        await _setup
            .ServiceProvider
            .GetRequiredService<Host>()
            .Database
            .EnsureCreatedAsync(_cancellationToken);

        A = await CreateAppAsync();
        B = await CreateAppAsync();
        Retained = await MakeDeviceAsync(Type, A, B);
        Single = await MakeDeviceAsync(Type, A);
    }

    /// <summary>Creates an app that no device references yet.</summary>
    internal async Task<string> CreateAppAsync()
    {
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { App.BaseSchema.Id },
                    applicationName = "owner",
                    applicationType = "deviceControl",
                }),
            App);

        return Id(await Store.CreateAsync(Scope, App, input, _cancellationToken));
    }

    /// <summary>
    ///     Creates a device of the seeded collection that references the apps, in a request scope of its own.
    /// </summary>
    internal async Task<string> CreateDeviceInOwnScopeAsync(
        params string[] apps
    )
    {
        using var lifetime = _provider.CreateScope();

        return Id(
            await lifetime
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(Scope, Type, DeviceInput(Type, apps), _cancellationToken));
    }

    private async Task<string> MakeDeviceAsync(
        ScimResourceTypeDefinition collection,
        params string[] apps
    ) => Id(await Store.CreateAsync(Scope, collection, DeviceInput(collection, apps), _cancellationToken));

    private static ScimResourceInput DeviceInput(
        ScimResourceTypeDefinition collection,
        string[] apps
    )
    {
        var members = JsonSerializer.SerializeToNode(
            apps
                .Select(id => new { value = id })
                .ToArray());

        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(Standard.BaseSchema.Id, Extension),
            ["active"] = true,
            [Extension] = new JsonObject { ["applications"] = members },
        };

        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), collection);
    }

    private static string Id(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");
}
