using System.Globalization;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetProtectedChild_SelectedSecret_ReturnsItWithNoStore(
        bool device
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resource = await ProtectedChildResource.CreateAsync(this, device, cancellationToken);

        // Act
        using var sensitive = await SendAsync(HttpMethod.Get, resource.SensitiveTarget, "cache", cancellationToken);

        // Assert
        using var issued = await ReadAsync(sensitive, cancellationToken);
        resource.AssertSecret(issued.RootElement);
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(sensitive.Headers.CacheControl, exactMatch: false)
                .NoStore);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetProtectedChild_ConditionalReadOfTheSecret_ReturnsNotModifiedWithNoStoreAndNoBody(
        bool device
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resource = await ProtectedChildResource.CreateAsync(this, device, cancellationToken);
        using var sensitive = await SendAsync(HttpMethod.Get, resource.SensitiveTarget, "cache", cancellationToken);
        using var conditional = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(resource.SensitiveTarget, UriKind.Relative));

        conditional.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "cache");
        conditional.Headers.Accept.ParseAdd("application/json");
        conditional.Headers.IfNoneMatch.Add(
            Assert.IsType<EntityTagHeaderValue>(sensitive.Headers.ETag, exactMatch: false));

        // Act
        using var confirmation = await Client.SendAsync(conditional, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, confirmation.StatusCode);
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(confirmation.Headers.CacheControl, exactMatch: false)
                .NoStore);

        Assert.Empty(await confirmation.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetProtectedChild_SelectionWithoutSecret_AllowsAPrivateCache(
        bool device
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resource = await ProtectedChildResource.CreateAsync(this, device, cancellationToken);

        // Act
        using var ordinary = await SendAsync(
            HttpMethod.Get,
            resource.Path + "?attributes=id",
            "cache",
            cancellationToken);

        // Assert
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(ordinary.Headers.CacheControl, exactMatch: false)
                .Private);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetProtectedChild_AfterDisclosureChange_OmitsTheSecretUnderANewValidator(
        bool device
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resource = await ProtectedChildResource.CreateAsync(this, device, cancellationToken);
        using var sensitive = await SendAsync(HttpMethod.Get, resource.SensitiveTarget, "cache", cancellationToken);
        App.Services.GetRequiredService<CacheCredentialReader>()
            .Generation++;

        // Act
        using var reduced = await SendAsync(HttpMethod.Get, resource.SensitiveTarget, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reduced.StatusCode);
        Assert.NotEqual(sensitive.Headers.ETag, reduced.Headers.ETag);
        using var current = await ReadAsync(reduced, cancellationToken);
        resource.AssertNoSecret(current.RootElement);
    }

    // WHY: A Device carries its secret in a pairing extension and a Badge in a protected list child, so the same
    // cache rules are proven for both kinds of protected child.
    private sealed class ProtectedChildResource
    {
        private const string Ble = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";
        private static readonly string s_method = ScimSchemaUris.PairingPassKey;
        private readonly bool _device;
        private readonly string _secret;

        private ProtectedChildResource(
            bool device,
            string path
        )
        {
            _device = device;
            _secret = device
                ? "123456"
                : "synthetic";

            Path = path;
            SensitiveTarget = path
                + "?attributes="
                + (device
                    ? s_method + ":key"
                    : "material.pin");
        }

        internal string Path { get; }
        internal string SensitiveTarget { get; }

        internal static async Task<ProtectedChildResource> CreateAsync(
            ScimIdentityJourneyTests journey,
            bool device,
            CancellationToken cancellationToken
        )
        {
            var payload = device
                ? JsonSerializer.Serialize(
                    new Dictionary<string, object>
                    {
                        ["schemas"] = new[] { ScimDeviceSchemas.Device.Id, Ble },
                        ["active"] = true,
                        [Ble] = new Dictionary<string, object>
                        {
                            ["deviceMacAddress"] = "02:00:00:00:00:01",
                            ["pairingMethods"] = new[] { s_method },
                            ["versionSupport"] = s_cacheBluetoothVersions,
                            [s_method] = new { key = 123456 },
                        },
                    })
                : """{"schemas":["urn:example:badge"],"material":[{"pin":"synthetic"}]}""";

            var collection = device
                ? "/cache-proof/Devices"
                : BadgeCollection;

            using var created = await journey.SendAsync(
                HttpMethod.Post,
                collection,
                "cache",
                payload,
                cancellationToken);

            RequireOutcome(HttpStatusCode.Created, created.StatusCode);
            using var body = await ReadAsync(created, cancellationToken);

            return new ProtectedChildResource(
                device,
                collection
                + "/"
                + body
                    .RootElement
                    .GetProperty("id")
                    .GetString());
        }

        internal void AssertSecret(
            JsonElement resource
        ) => Assert.Equal(_secret, ReadSecret(resource));

        internal void AssertNoSecret(
            JsonElement resource
        ) => Assert.Null(ReadSecret(resource));

        /// <summary>
        /// Reads the protected secret of the resource: the pairing key of a device or the first PIN of a badge; a
        /// withheld secret reads as null.
        /// </summary>
        private string? ReadSecret(
            JsonElement resource
        )
        {
            if (_device)
            {
                return resource.TryGetProperty(Ble, out var extension)
                    && extension.TryGetProperty(s_method, out var pairing)
                    && pairing.TryGetProperty("key", out var key)
                        ? key
                            .GetInt32()
                            .ToString(CultureInfo.InvariantCulture)
                        : null;
            }

            return resource.TryGetProperty("material", out var materials)
                ? materials
                    .EnumerateArray()
                    .Where(material => material.TryGetProperty("pin", out _))
                    .Select(material => material
                        .GetProperty("pin")
                        .GetString())
                    .FirstOrDefault()
                : null;
        }
    }
}
