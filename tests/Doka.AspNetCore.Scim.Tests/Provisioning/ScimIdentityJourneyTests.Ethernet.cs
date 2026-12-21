namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EthernetSchema = "urn:ietf:params:scim:schemas:extension:ethernet-mab:2.0:Device";
    private const string OriginalEthernetAddress = "2C:54:91:88:C9:E2";
    private const string ReplacementEthernetAddress = "02:00:5E:10:00:AB";

    private const string EthernetDevice = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{EthernetSchema}}}"],"active":true,
         "{{{EthernetSchema}}}":{"deviceMacAddress":"{{{OriginalEthernetAddress}}}"}}
        """;

    private const string ReplaceEthernetAddressPatch = $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"{{{EthernetSchema}}}:deviceMacAddress","value":"{{{ReplacementEthernetAddress}}}"}]}
        """;

    [Fact]
    public async Task GetEthernetSchema_Discovery_PublishesOneRequiredCaseInsensitiveNonUniqueAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var description = await SendAsync(
            HttpMethod.Get,
            "/cache-proof/Schemas/" + EthernetSchema,
            "device-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, description.StatusCode);
        using var schema = await ReadAsync(description, cancellationToken);
        var field = Assert.Single(
            schema
                .RootElement
                .GetProperty("attributes")
                .EnumerateArray());

        Assert.Equal(
            "deviceMacAddress",
            field
                .GetProperty("name")
                .GetString());

        Assert.Equal(
            "readWrite",
            field
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "none",
            field
                .GetProperty("uniqueness")
                .GetString());

        Assert.Equal(
            "default",
            field
                .GetProperty("returned")
                .GetString());

        Assert.Equal(
            "string",
            field
                .GetProperty("type")
                .GetString());

        Assert.True(
            field
                .GetProperty("required")
                .GetBoolean());

        Assert.False(
            field
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.False(
            field
                .GetProperty("caseExact")
                .GetBoolean());
    }

    [Fact]
    public async Task PostEthernetDevice_AddressAlreadyInUse_CreatesASecondDeviceWithThatAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (firstId, _) = await CreateDeviceResourceAsync("Devices", EthernetDevice, cancellationToken);

        // Act
        using var added = await SendAsync(HttpMethod.Post, "Devices", DeviceActor, EthernetDevice, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        using var device = await ReadAsync(added, cancellationToken);
        Assert.Equal(
            OriginalEthernetAddress,
            device
                .RootElement
                .GetProperty(EthernetSchema)
                .GetProperty("deviceMacAddress")
                .GetString());

        Assert.NotEqual(
            firstId,
            device
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task PatchEthernetDevice_AddressOfAnotherDevice_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (firstId, _) = await CreateDeviceResourceAsync("Devices", EthernetDevice, cancellationToken);
        await CreateDeviceResourceAsync(
            "Devices",
            EthernetDevice.Replace(OriginalEthernetAddress, ReplacementEthernetAddress, StringComparison.Ordinal),
            cancellationToken);

        // Act
        using var changed = await SendAsync(
            HttpMethod.Patch,
            "Devices/" + firstId,
            DeviceActor,
            ReplaceEthernetAddressPatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }

    [Theory]
    [InlineData(OriginalEthernetAddress, 0)]
    [InlineData(ReplacementEthernetAddress, 1)]
    public async Task GetEthernetDevices_AddressFilterInAnotherCaseAfterOneUpdate_FindsOnlyTheMatchingDevice(
        string address,
        int matched
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (updatedId, _) = await CreateDeviceResourceAsync("Devices", EthernetDevice, cancellationToken);
        using var changed = await SendAsync(
            HttpMethod.Patch,
            "Devices/" + updatedId,
            DeviceActor,
            ReplaceEthernetAddressPatch,
            cancellationToken);

        var (sharedId, _) = await CreateDeviceResourceAsync("Devices", EthernetDevice, cancellationToken);

        var filter = EthernetSchema + ":deviceMacAddress eq " + JsonSerializer.Serialize(address.ToLowerInvariant());

        // Act
        using var result = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        using var page = await ReadAsync(result, cancellationToken);
        var hit = Assert.Single(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        string?[] candidates = [sharedId, updatedId];
        Assert.Equal(
            candidates[matched],
            hit
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            address,
            hit
                .GetProperty(EthernetSchema)
                .GetProperty("deviceMacAddress")
                .GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"deviceMacAddress":["2C:54:91:88:C9:E2"]}""")]
    [InlineData("""{"deviceMacAddress":"50:32:5F:FF:FE:E7:67:28"}""")]
    public async Task PostEthernetDevice_InvalidExtension_Returns400WithoutResourceOrJournal(
        string extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var create = $$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{EthernetSchema}}}"],"active":true,
             "{{{EthernetSchema}}}":{{{extension}}}}
            """;

        // Act
        using var rejected = await SendAsync(HttpMethod.Post, "Devices", DeviceActor, create, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        Assert.False(
            await db
                .Set<ScimResourceRecord>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(cancellationToken));
    }
}
