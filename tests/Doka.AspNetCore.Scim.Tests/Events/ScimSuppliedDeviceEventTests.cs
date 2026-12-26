using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Projection;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>
///     The full event of a device PATCH beside values the provider supplies: a writable default is part of the event,
///     and a read-only value, which a PATCH cannot carry, leaves no full event.
/// </summary>
public sealed class ScimSuppliedDeviceEventTests
{
    private const string AddressMode = ScimSchemaUris.Ble + ":isRandom";

    private const string DeviceBody = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device"],"active":true}""";

    [Theory]
    [InlineData("add", "", 2)]
    [InlineData("replace", "", 2)]
    [InlineData("add", ",\"isRandom\":false", 1)]
    public async Task Patch_NewBluetoothExtension_PublishesTheAddressMode(
        string operation,
        string sent,
        int operations
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher();
        await using var host = await StartAsync(publisher, cancellationToken);
        var device = await CreateAsync(host, "/Devices", DeviceBody, cancellationToken);

        // Act
        var (status, stored) = await PatchAsync(
            host,
            device,
            operation,
            ScimSchemaUris.Ble,
            $$"""
            {"deviceMacAddress":"02:00:00:00:00:02","versionSupport":["5.4"],
            "pairingMethods":["{{ScimSchemaUris.PairingNull}}"]{{sent}}}
            """,
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, stored.ToString());
        var published = Assert.IsType<JsonArray>(
            Assert
                .IsType<JsonObject>(publisher.Full)["Operations"]);

        Assert.Equal(operations, published.Count);
        var mode = operations == 2
            ? published[1]?["value"]
            : published[0]?["value"]?[AddressMode];

        Assert.Equal(
            stored
                .GetProperty(ScimSchemaUris.Ble)
                .GetProperty("isRandom")
                .GetBoolean(),
            (bool?)mode);
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"BLE:isRandom"}""")]
    [InlineData("""{"op":"add","path":"BLE:isRandom","value":true},{"op":"remove","path":"BLE:isRandom"}""")]
    public async Task Patch_RemovedAddressMode_PublishesTheDefault(
        string operations
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher();
        await using var host = await StartAsync(publisher, cancellationToken);
        var device = await CreateAsync(
            host,
            "/Devices",
            $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{ScimSchemaUris.Ble}}"],"active":true,
            "{{ScimSchemaUris.Ble}}":{"deviceMacAddress":"C2:00:00:00:00:02","versionSupport":["5.4"],
            "isRandom":true,"pairingMethods":["{{ScimSchemaUris.PairingNull}}"]} }
            """,
            cancellationToken);

        // Act
        var (status, stored) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Devices/" + device,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{{operations.Replace("BLE", ScimSchemaUris.Ble, StringComparison.Ordinal)}}]}
            """);

        // Assert
        Assert.True(status == HttpStatusCode.OK, stored.ToString());
        Assert.False(
            stored
                .GetProperty(ScimSchemaUris.Ble)
                .GetProperty("isRandom")
                .GetBoolean());

        var published = Assert.IsType<JsonArray>(
            Assert
                .IsType<JsonObject>(publisher.Full)["Operations"]);

        Assert.Equal(AddressMode, (string?)published[^1]?["path"]);
        Assert.False((bool?)published[^1]?["value"]);
    }

    [Fact]
    public async Task Patch_NewBluetoothExtensionForARecipientWithoutTheAddressMode_PublishesNoAddressMode()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher { Hidden = "isRandom" };
        await using var host = await StartAsync(publisher, cancellationToken);
        var device = await CreateAsync(host, "/Devices", DeviceBody, cancellationToken);

        // Act
        var (status, stored) = await PatchAsync(
            host,
            device,
            "add",
            ScimSchemaUris.Ble,
            $$"""
            {"deviceMacAddress":"02:00:00:00:00:02","versionSupport":["5.4"],
            "pairingMethods":["{{ScimSchemaUris.PairingNull}}"]}
            """,
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, stored.ToString());
        var full = Assert.IsType<JsonObject>(publisher.Full);
        Assert.DoesNotContain("isRandom", full.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Patch_ReadOnlyEndpointOfTheServer_LeavesNoFullEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher();
        await using var host = await StartAsync(publisher, cancellationToken);
        var app = await CreateAsync(
            host,
            "/EndpointApps",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:EndpointApp"],
            "applicationType":"deviceControl","applicationName":"App"}
            """,
            cancellationToken);

        var device = await CreateAsync(host, "/Devices", DeviceBody, cancellationToken);

        // Act
        var (status, stored) = await PatchAsync(
            host,
            device,
            "add",
            ScimSchemaUris.EndpointApplications,
            $$"""{"applications":[{"value":"{{app}}"}]}""",
            cancellationToken);

        // Assert
        Assert.True(status == HttpStatusCode.OK, stored.ToString());
        Assert.True(
            stored
                .GetProperty(ScimSchemaUris.EndpointApplications)
                .TryGetProperty("deviceControlEnterpriseEndpoint", out _));

        Assert.Equal("PATCH", publisher.Method);
        Assert.Null(publisher.Full);
    }

    [Fact]
    public async Task Post_EndpointAppWithACertificate_PublishesTheCertificateAsOneObject()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher();
        await using var host = await StartAsync(publisher, cancellationToken);

        // Act
        await CreateAsync(
            host,
            "/EndpointApps",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:EndpointApp"],
            "applicationType":"deviceControl","applicationName":"App",
            "certificateInfo":{"subjectName":"host.example"}}
            """,
            cancellationToken);

        // Assert
        Assert.Equal("POST", publisher.Method);
        var certificate = Assert.IsType<JsonObject>(
            Assert
                .IsType<JsonObject>(publisher.Full)["certificateInfo"]);

        Assert.Equal("host.example", (string?)certificate["subjectName"]);
    }

    private static Task<ScimProviderTestHost> StartAsync(
        RecordingPublisher publisher,
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimDeviceResourceTypes.Device, ScimDeviceResourceTypes.EndpointApp],
            ConfigureServices = services =>
            {
                services.AddSingleton<IScimPublicationPreparer>(publisher);
                services.AddSingleton<IScimEnterpriseEndpointResolver, Routing>();
                services.AddSingleton<IScimEndpointAuthenticationPolicy, Routing>();
                services.AddSingleton<IDataProtectionProvider>(new RetainedKeys());
            },
        };

        policy.ProvisionedTypes.Add("Device");
        policy.ProvisionedTypes.Add("EndpointApp");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        string path,
        string body,
        CancellationToken cancellationToken
    )
    {
        var created = await host.ReadAsync(HttpMethod.Post, path, HttpStatusCode.Created, cancellationToken, body);

        return created
                .GetProperty("id")
                .GetString()
            ?? string.Empty;
    }

    private static Task<(HttpStatusCode Status, JsonElement Body)> PatchAsync(
        ScimProviderTestHost host,
        string device,
        string operation,
        string extension,
        string value,
        CancellationToken cancellationToken
    ) => host.AnswerAsync(
        HttpMethod.Patch,
        "/Devices/" + device,
        cancellationToken,
        $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"{{operation}}","value":{"{{extension}}":{{value}}} }]}
        """);

    /// <summary>Builds the full event of every write for a recipient that may not read <see cref="Hidden" />.</summary>
    private sealed class RecordingPublisher : IScimPublicationPreparer
    {
        internal string? Hidden { get; init; }

        internal string? Method { get; private set; }

        internal JsonObject? Full { get; private set; }

        public Task<IReadOnlyList<ScimPreparedPublication>> PrepareAsync(
            ScimPublicationChange change,
            ScimPublicationState state,
            CancellationToken cancellationToken
        )
        {
            Method = change.Method;
            Full = state.Full(
                change,
                new ScimProvisioningScope(ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId, "reader")
                    .WithServiceBase(new Uri("https://scim.example/scim/v2/")),
                new ScimResourceProjection(change.Type, static _ => true, (_, field) => field != Hidden),
                static _ => true);

            return Task.FromResult<IReadOnlyList<ScimPreparedPublication>>([]);
        }
    }

    private sealed class Routing : IScimEnterpriseEndpointResolver, IScimEndpointAuthenticationPolicy
    {
        public ScimEndpointAuthentication ChooseAuthentication(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            JsonElement certificateInfo
        ) => certificateInfo.ValueKind == JsonValueKind.Object
            ? ScimEndpointAuthentication.Certificate
            : ScimEndpointAuthentication.Prearranged;

        public Task<ScimEnterpriseEndpoints?> ResolveAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string deviceId,
            IReadOnlyList<string> endpointApplicationIds,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimEnterpriseEndpoints?>(
            new ScimEnterpriseEndpoints("https://services.example/control/" + deviceId));
    }

    /// <summary>Stands in for a host key ring, which the search key of Bluetooth devices requires.</summary>
    private sealed class RetainedKeys : IDataProtectionProvider
    {
        private readonly ScimReplaceableKeyRing _keys = new();

        public IDataProtector CreateProtector(
            string purpose
        ) => _keys.CreateProtector(purpose);
    }
}
