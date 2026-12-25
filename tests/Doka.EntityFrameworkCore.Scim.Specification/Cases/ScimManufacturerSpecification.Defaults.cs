using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Projection;
using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimManufacturerPolicyLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManufacturerSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task Post_BleAndDppDevicesWithAndWithoutTheRandomFlag_Return201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        ScimManufacturerPolicyLab.Reply[] replies =
        [
            await lab.SendAsync(HttpMethod.Post, Lab.BluetoothWithoutRandomFlag(Lab.Mac), source: Lab.DefaultSource),
            await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("C2:00:00:00:00:B0"), source: Lab.DefaultSource),
            await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("C2:00:00:00:00:B1", true), source: Lab.DefaultSource),
            await lab.SendAsync(HttpMethod.Post, Lab.Wifi(null), source: Lab.DefaultSource),
        ];

        // Assert
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.Created, reply.Status));
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_MobilityOfADeviceWithAFalseRandomFlag_KeepsTheFlagFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await ArrangeDefaultsAsync(lab);

        // Act
        var reply = await lab.PatchAsync(
            lab.IdOf("explicitFalse"),
            Lab.DefaultSource,
            new
            {
                op = "add",
                path = Lab.Ble + ":mobility",
                value = true,
            });

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var device = await lab.ReadAsync(Lab.DefaultScope, lab.IdOf("explicitFalse"));
        var ble = device.Resource.GetProperty(Lab.Ble);
        Assert.Equal(
            (true, false),
            (ble
                .GetProperty("mobility")
                .GetBoolean(), ble
                .GetProperty("isRandom")
                .GetBoolean()));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_DeviceWithoutTheRandomFlag_RecordsFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var id = await lab.CreateAsync("omitted", Lab.BluetoothWithoutRandomFlag(Lab.Mac), Lab.DefaultSource);

        // Assert
        var device = await lab.ReadAsync(Lab.DefaultScope, id);
        Assert.False(
            device
                .Resource
                .GetProperty(Lab.Ble)
                .GetProperty("isRandom")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines("eq false", "omitted explicitFalse")]
    [DatabaseLines("eq true", "explicitTrue")]
    [DatabaseLines("pr", "omitted explicitFalse explicitTrue")]
    public async Task SearchAsync_RandomFlagFilter_TreatsAnOmittedFlagAsFalse(
        int databaseLevel,
        int efLevel,
        string condition,
        string names
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await ArrangeDefaultsAsync(lab);
        var expected = names
            .Split(' ')
            .Select(lab.IdOf)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var request = Lab.DefaultRequest(Lab.Ble + ":isRandom " + condition, "id", false, 10);

        // Act
        var page = await lab.SearchAsync(request);

        // Assert
        Assert.Equal(expected.Length, page.TotalResults);
        Assert.Equal(
            expected,
            page
                .Resources
                .Select(row => row.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines("")]
    [DatabaseLines(Lab.JustWorks + ":key")]
    public async Task GetAsync_JustWorksDevice_KeepsTheMethodAndItsNullKeyUnderTheSelection(
        int databaseLevel,
        int efLevel,
        string selected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var id = await lab.CreateAsync("marked", Lab.JustWorksMarker(), Lab.DefaultSource);

        // Act
        var stored = await lab.ReadAsync(Lab.DefaultScope, id);

        // Assert
        var projection = new ScimResourceProjection(
            ScimDeviceResourceTypes.Device,
            _ => true,
            (_, _) => true,
            selected.Length == 0
                ? null
                : [selected]);

        var marker = Assert.IsType<JsonObject>(
            projection
                .Apply(stored.Resource)[Lab.Ble]?[Lab.JustWorks]);

        Assert.True(marker.ContainsKey("key"));
        Assert.Null(marker["key"]);
        Assert.Contains(
            Lab.JustWorks,
            stored
                .Resource
                .GetProperty(Lab.Ble)
                .GetProperty("pairingMethods")
                .EnumerateArray()
                .Select(method => method.GetString()));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SortedByAnUnassignedKeyFirstPage_ReturnsTheFirstThreeByIdWithoutASortValue(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await ArrangeDefaultsAsync(lab);
        await lab.CreateAsync("marked", Lab.JustWorksMarker(), Lab.DefaultSource);
        var ids = SortedIds(lab);
        var request = Lab.DefaultRequest(null, Lab.JustWorks + ":key", descending, 3);

        // Act
        var page = await lab.SearchAsync(request);

        // Assert
        Assert.Equal(ids.Length, page.TotalResults);
        Assert.Equal(
            ids[..3],
            page
                .Resources
                .Select(item => item.Id)
                .ToArray());

        Assert.Null(
            Assert.IsType<ScimSearchPosition>(page.Next)
                .SortValue);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SortedByAnUnassignedKeySecondPage_ReturnsTheRestAndOnlyAPreviousPosition(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await ArrangeDefaultsAsync(lab);
        await lab.CreateAsync("marked", Lab.JustWorksMarker(), Lab.DefaultSource);
        var ids = SortedIds(lab);
        var request = Lab.DefaultRequest(null, Lab.JustWorks + ":key", descending, 3);
        var first = await lab.SearchAsync(request);

        // Act
        var page = await lab.SearchAsync(request with { After = first.Next });

        // Assert
        Assert.Equal(
            ids[3..],
            page
                .Resources
                .Select(item => item.Id)
                .ToArray());

        Assert.Null(page.Next);
        Assert.NotNull(page.Previous);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SortedByAnUnassignedKeyBackFromTheSecondPage_ReturnsTheFirstThree(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await ArrangeDefaultsAsync(lab);
        await lab.CreateAsync("marked", Lab.JustWorksMarker(), Lab.DefaultSource);
        var ids = SortedIds(lab);
        var request = Lab.DefaultRequest(null, Lab.JustWorks + ":key", descending, 3);
        var first = await lab.SearchAsync(request);
        var second = await lab.SearchAsync(request with { After = first.Next });

        // Act
        var page = await lab.SearchAsync(
            request with
            {
                After = second.Previous,
                Backward = true,
            });

        // Assert
        Assert.Equal(
            ids[..3],
            page
                .Resources
                .Select(item => item.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SortedByAnUnassignedKeyFromTheFourthResult_ReturnsTheRest(
        int databaseLevel,
        int efLevel,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await ArrangeDefaultsAsync(lab);
        await lab.CreateAsync("marked", Lab.JustWorksMarker(), Lab.DefaultSource);
        var ids = SortedIds(lab);
        var request = Lab.DefaultRequest(null, Lab.JustWorks + ":key", descending, 3);

        // Act
        var page = await lab.SearchAsync(request with { StartIndex = 4 });

        // Assert
        Assert.Equal(
            ids[3..],
            page
                .Resources
                .Select(item => item.Id)
                .ToArray());
    }

    /// <summary>
    /// Creates Bluetooth devices with distinct addresses without, with a false and with a true random flag, and a DPP
    /// device.
    /// </summary>
    private static async Task ArrangeDefaultsAsync(
        Lab lab
    )
    {
        await lab.CreateAsync("omitted", Lab.BluetoothWithoutRandomFlag(Lab.Mac), Lab.DefaultSource);
        await lab.CreateAsync("explicitFalse", Lab.Bluetooth("C2:00:00:00:00:B0"), Lab.DefaultSource);
        await lab.CreateAsync("explicitTrue", Lab.Bluetooth("C2:00:00:00:00:B1", true), Lab.DefaultSource);
        await lab.CreateAsync("wifi", Lab.Wifi(null), Lab.DefaultSource);
    }

    /// <summary>The ids of every device of the default source, in ordinal order.</summary>
    private static string[] SortedIds(
        Lab lab
    ) => ScimManufacturerValues
        .DefaultNames
        .Select(lab.IdOf)
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
