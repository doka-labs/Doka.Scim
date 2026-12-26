using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Ids a host allocates for endpoint applications: version 7 UUIDs, opaque ids that devices cannot reference, and
/// colliding ids that concurrent creates compete for.
/// </summary>
public abstract class ScimIdAllocationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string OpaqueId = "standalone % device";

    protected ScimIdAllocationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EndpointAppInANativeUuidSource_AllocatesAVersion7Id(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var saved = await store.CreateAsync(
            ScimIdAllocationValues.Native,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        // Assert
        Assert.Equal(
            7,
            Guid.Parse(IdOf(saved))
                .Version);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_DeviceReferencingTheAppInUpperCase_StoresTheCanonicalIdAndLocation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        var id = IdOf(
            await store.CreateAsync(
                ScimIdAllocationValues.Native,
                ScimIdAllocationValues.App,
                ScimIdAllocationValues.AppInput,
                cancellationToken));

        // Act
        var attached = await store.CreateAsync(
            ScimIdAllocationValues.Native,
            ScimIdAllocationValues.Device,
            DeviceInput(id),
            cancellationToken);

        // Assert
        var link = attached
            .Resource
            .GetProperty(ScimIdAllocationValues.Extension)
            .GetProperty("applications")[0];

        Assert.Equal(
            id,
            link
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "https://example.test/scim/EndpointApps/" + id,
            link
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EndpointAppInAnOpaqueSource_UsesTheAllocatedOpaqueId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var saved = await store.CreateAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        // Assert
        Assert.Equal(OpaqueId, IdOf(saved));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_EndpointAppWithAnOpaqueId_ReturnsTheApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        await store.CreateAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        // Act
        var app = await store.GetAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.App,
            OpaqueId,
            cancellationToken);

        // Assert
        Assert.NotNull(app);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_DeviceReferencingAnAppWithAnOpaqueId_Returns400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        await store.CreateAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await store.CreateAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.Device,
            DeviceInput(OpaqueId),
            cancellationToken));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EndpointAppAfterItsOpaqueIdWasDeleted_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        await store.CreateAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        await store.DeleteAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.App,
            OpaqueId,
            null,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateAsync(
            ScimIdAllocationValues.Opaque,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken));

        // Assert
        var collision = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, collision.Status);
    }

    [Theory]
    [DatabaseLines("collision")]
    [DatabaseLines("cross-type")]
    public async Task CreateAsync_TwoCreatesRacingForTheSameAllocatedId_CreatesOneAndRejectsTheOther(
        int databaseLevel,
        int efLevel,
        string source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var raceScope = new ScimProvisioningScope("allocation", source, "owner");
        await WarmInventoryAsync(host, raceScope, cancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var competitor = ScimIdAllocationValues.Competitors[source];
        var first = CompeteAsync(
            host,
            raceScope,
            gate.Task,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        var second = CompeteAsync(host, raceScope, gate.Task, competitor.Type, competitor.Input, cancellationToken);

        // Act
        gate.SetResult();
        var outcomes = await Task.WhenAll(first, second);

        // Assert
        Assert.Equal(
            [201, 409],
            outcomes
                .Order()
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_IdReservedByAPendingAsynchronousCreate_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var scope = new ScimProvisioningScope("allocation", "collision", "owner");
        await AcceptPendingAppAsync(host, scope, Task.CompletedTask, cancellationToken);

        // Act
        var status = await CompeteAsync(
            host,
            scope,
            Task.CompletedTask,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        // Assert
        Assert.Equal(409, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_RacingWithACreateForTheSameId_AcceptsOneOfTheTwo(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var scope = new ScimProvisioningScope("allocation", "collision", "owner");
        await WarmInventoryAsync(host, scope, cancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = AcceptPendingAppAsync(host, scope, gate.Task, cancellationToken);
        var direct = CompeteAsync(
            host,
            scope,
            gate.Task,
            ScimIdAllocationValues.App,
            ScimIdAllocationValues.AppInput,
            cancellationToken);

        // Act
        gate.SetResult();
        var accepted = await pending;
        var status = await direct;

        // Assert
        Assert.Equal(
            accepted
                ? 409
                : 201,
            status);
    }

    /// <summary>
    /// Accepts a pending create under the id the host allocates to every endpoint application of the inventory and
    /// reports whether the reservation was free.
    /// </summary>
    private static async Task<bool> AcceptPendingAppAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        Task start,
        CancellationToken cancellationToken
    )
    {
        await using var di = host.CreateScope();
        var store = di.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var intent = new ScimAsyncIntent(
            Guid
                .NewGuid()
                .ToString("N"),
            scope,
            ScimIdAllocationValues.App.Name,
            "POST",
            ScimIdAllocationValues.CollidingId,
            RandomNumberGenerator.GetBytes(64))
        {
            CollectionKey = ScimAsyncIntent.CollectionKeyFor(ScimIdAllocationValues.App),
        };

        await start;
        try
        {
            await store.AcceptAsync(intent, cancellationToken);

            return true;
        }
        catch (ScimProtocolException error) when (error.ScimType == "uniqueness")
        {
            return false;
        }
    }

    private static ScimResourceInput DeviceInput(
        string appId
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object>
            {
                ["schemas"] =
                    new[] { ScimIdAllocationValues.Device.BaseSchema.Id, ScimIdAllocationValues.Extension },
                ["active"] = true,
                [ScimIdAllocationValues.Extension] =
                    new { applications = new[] { new { value = appId.ToUpperInvariant() } } },
            }),
        ScimIdAllocationValues.Device);

    private static string IdOf(
        ScimResourceSnapshot saved
    ) => saved
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The created resource has no id.");

    /// <summary>Creates a group so that the inventory of the race scope exists before the race.</summary>
    private static async Task WarmInventoryAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        await using var di = host.CreateScope();
        var group = ScimIdentityResourceTypes.Group;
        await di
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                scope,
                group,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { group.BaseSchema.Id },
                            displayName = "warm inventory",
                        }),
                    group),
                cancellationToken);
    }

    /// <summary>Creates once the gate opens and reports 201, or the status of a uniqueness rejection.</summary>
    private static async Task<int> CompeteAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        Task start,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        CancellationToken cancellationToken
    )
    {
        await using var di = host.CreateScope();
        var writer = di.ServiceProvider.GetRequiredService<IScimResourceService>();
        await start;
        try
        {
            await writer.CreateAsync(scope, type, input, cancellationToken);

            return 201;
        }
        catch (ScimProtocolException error) when (error.ScimType == "uniqueness")
        {
            return error.Status;
        }
    }
}
