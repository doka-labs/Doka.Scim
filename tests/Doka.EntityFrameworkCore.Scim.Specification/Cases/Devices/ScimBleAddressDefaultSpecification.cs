namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBleAddressDefaultSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Ble = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";
    private const string Method = "urn:ietf:params:scim:schemas:extension:pairingNull:2.0:Device";
    private const string AddressKind = Ble + ":isRandom";
    private const string Local = "local";
    private const string Random = "random";
    private const string Other = "other";

    protected ScimBleAddressDefaultSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_WithoutIsRandomUnderAPolicyDenyingIt_StoresTheDefaultFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.StartAsync(database);

        // Act
        var created = await devices.Writer.CreateAsync(
            devices.Restricted,
            ScimDeviceResourceTypes.Device,
            Device("first", null),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.False(IsRandom(created));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ExplicitIsRandomUnderAPolicyDenyingIt_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.StartAsync(database);

        // Act
        var exception = await Record.ExceptionAsync(async () => await devices.Writer.CreateAsync(
            devices.Restricted,
            ScimDeviceResourceTypes.Device,
            Device("restricted", false),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(exception)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ExplicitIsRandomTrue_ReturnsTrue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.StartAsync(database);

        // Act
        var created = await devices.Writer.CreateAsync(
            devices.Scope,
            ScimDeviceResourceTypes.Device,
            Device("random", true),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(IsRandom(created));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_DeviceWithoutTheBleExtension_OmitsTheExtension(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.StartAsync(database);

        // Act
        var created = await devices.Writer.CreateAsync(
            devices.Scope,
            ScimDeviceResourceTypes.Device,
            Device("other", null, false),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.False(created.Resource.TryGetProperty(Ble, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_DeviceCreatedWithoutIsRandom_ReturnsTheDefaultFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var device = await devices.Writer.GetAsync(
            devices.Scope,
            ScimDeviceResourceTypes.Device,
            devices.Id(Local),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(device);
        Assert.False(IsRandom(device));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ReadPolicyDenyingIsRandom_OmitsTheDefault(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var hidden = await devices.Writer.GetAsync(
            devices.Scope.WithReadPolicy((_, field) => field != "isRandom"),
            ScimDeviceResourceTypes.Device,
            devices.Id(Local),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(hidden);
        Assert.False(
            hidden
                .Resource
                .GetProperty(Ble)
                .TryGetProperty("isRandom", out _));
    }

    [Theory]
    [DatabaseLines("eq false", Local)]
    [DatabaseLines("ne true", Local)]
    [DatabaseLines("eq true", Random)]
    [DatabaseLines("eq null", Other)]
    public async Task SearchAsync_FilterOnIsRandom_FindsTheDeviceWhoseEffectiveValueMatches(
        int databaseLevel,
        int efLevel,
        string filter,
        string expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var page = await devices.QueryAsync(filter: filter);

        // Assert
        Assert.Equal(
            devices.Id(expected),
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("pr")]
    [DatabaseLines("ne null")]
    public async Task SearchAsync_PresenceFilterOnIsRandom_CountsTheDefaultAsPresent(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var page = await devices.QueryAsync(filter: filter);

        // Assert
        Assert.Equal(2, page.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByIsRandom_OrdersTheDefaultFirstAndTheAbsentValueLast(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var sorted = await devices.QueryAsync(sort: AddressKind);

        // Assert
        Assert.Equal(
            [devices.Id(Local), devices.Id(Random), devices.Id(Other)],
            sorted
                .Resources
                .Select(r => r.Id)
                .ToArray());

        Assert.NotNull(sorted.Snapshots);
        Assert.False(IsRandom(sorted.Snapshots[0]));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FirstPageSortedByIsRandom_ReturnsTheDefaultDeviceAndAContinuation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var firstPage = await devices.QueryAsync(sort: AddressKind, count: 1);

        // Assert
        Assert.Equal(
            devices.Id(Local),
            Assert.Single(firstPage.Resources)
                .Id);

        Assert.NotNull(firstPage.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SecondPageSortedByIsRandom_ContinuesWithTheRandomDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);
        var firstPage = await devices.QueryAsync(sort: AddressKind, count: 1);
        var next = firstPage.Next ?? throw new InvalidOperationException("The first page has no continuation.");

        // Act
        var secondPage = await devices.QueryAsync(sort: AddressKind, count: 1, after: next);

        // Assert
        Assert.Equal(
            devices.Id(Random),
            Assert.Single(secondPage.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("eq false", null)]
    [DatabaseLines(null, AddressKind)]
    public async Task SearchAsync_FilterOrSortOnAnUnreadableIsRandom_IsRejected(
        int databaseLevel,
        int efLevel,
        string? filter,
        string? sort
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var exception = await Record.ExceptionAsync(async () => await devices.QueryAsync(filter, sort, false));

        // Assert
        Assert.IsType<ScimProtocolException>(exception);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_WithoutReadPermissionForIsRandom_OmitsItFromEveryResult(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var page = await devices.QueryAsync(read: false);

        // Assert
        Assert.NotNull(page.Snapshots);
        Assert.All(
            page.Snapshots,
            result => Assert.False(
                result.Resource.TryGetProperty(Ble, out var ble) && ble.TryGetProperty("isRandom", out _)));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ClearingIsRandomUnderAPolicyDenyingIt_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var exception = await Record.ExceptionAsync(async () => await devices.Writer.ReplaceAsync(
            devices.Restricted,
            ScimDeviceResourceTypes.Device,
            devices.Id(Random),
            Device("random", false),
            null,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(exception)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_OmittingIsRandomUnderAPolicyDenyingIt_KeepsTheStoredValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var replaced = await devices.Writer.ReplaceAsync(
            devices.Restricted,
            ScimDeviceResourceTypes.Device,
            devices.Id(Random),
            Device("random", null, randomAddress: true),
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(IsRandom(replaced));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_WithoutIsRandom_RestoresTheDefaultFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);

        // Act
        var replaced = await devices.Writer.ReplaceAsync(
            devices.Scope,
            ScimDeviceResourceTypes.Device,
            devices.Id(Random),
            Device("random", null),
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.False(IsRandom(replaced));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RemovingIsRandom_StoresTheDefaultUnderANewRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);
        var changed = await devices.ReplaceRandomAsync(true);

        // Act
        var cleared = await devices.RemoveIsRandomAsync();

        // Assert
        Assert.True(cleared.Revision > changed.Revision);
        Assert.False(IsRandom(cleared));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RemovingAnIsRandomThatIsAlreadyTheDefault_KeepsTheRevisionAndTheDefault(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var devices = await BleDevices.SeedAsync(database);
        await devices.ReplaceRandomAsync(true);
        var cleared = await devices.RemoveIsRandomAsync();

        // Act
        var noChange = await devices.RemoveIsRandomAsync();

        // Assert
        Assert.Equal(cleared.Revision, noChange.Revision);
        var stored = await devices.Writer.GetAsync(
            devices.Scope,
            ScimDeviceResourceTypes.Device,
            devices.Id(Random),
            TestContext.Current.CancellationToken);

        Assert.NotNull(stored);
        Assert.False(IsRandom(stored));
    }

    private static bool IsRandom(
        ScimResourceSnapshot snapshot
    ) => snapshot
        .Resource
        .GetProperty(Ble)
        .GetProperty("isRandom")
        .GetBoolean();

    private static ScimResourceInput Device(
        string label,
        bool? random,
        bool bluetooth = true,
        bool randomAddress = false
    )
    {
        var type = ScimDeviceResourceTypes.Device;
        var value = new Dictionary<string, object>
        {
            ["schemas"] = bluetooth
                ? new[] { type.BaseSchema.Id, Ble }
                : [type.BaseSchema.Id],
            ["displayName"] = label,
            ["active"] = true,
        };

        if (bluetooth)
        {
            var fields = new Dictionary<string, object>
            {
                // WHY: MAC addresses are unique within the tenant, so each label owns its own last octet.
                ["deviceMacAddress"] = (random == true || randomAddress
                        ? "C0:01:02:03:04:"
                        : "00:01:02:03:04:")
                    + (label.Sum(character => character) % 256).ToString("X2", CultureInfo.InvariantCulture),
                ["pairingMethods"] = new[] { Method },
                ["versionSupport"] = new[] { "5.4" },
                [Method] = new(),
            };

            if (random.HasValue)
            {
                fields["isRandom"] = random.Value;
            }

            value[Ble] = fields;
        }

        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(value), type);
    }
}
