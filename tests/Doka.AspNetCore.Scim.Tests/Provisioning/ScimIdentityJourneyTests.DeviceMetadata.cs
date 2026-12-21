namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string CollectorApp = """{"applicationType":"telemetry","applicationName":"Collector"}""";

    private TimeProvider? _clock;

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""")]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp)]
    public async Task PostDeviceResource_NewResource_PublishesVersionAndLocationWithoutExternalId(
        string type,
        string collection,
        string fields
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            collection,
            DeviceActor,
            MetadataDeviceInput(type, fields),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        var resource = body.RootElement;
        Assert.False(resource.TryGetProperty("externalId", out _));
        var meta = resource.GetProperty("meta");
        var version = Assert.IsType<string>(
            meta
                .GetProperty("version")
                .GetString(),
            exactMatch: false);

        Assert.Matches("^(W/)?\"[^\"]+\"$", version);
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(created.Headers.ETag, exactMatch: false)
                .ToString(),
            version);

        Assert.Equal(
            meta
                .GetProperty("location")
                .GetString(),
            Assert.IsType<Uri>(created.Content.Headers.ContentLocation, exactMatch: false)
                .AbsoluteUri);
    }

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""")]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp)]
    public async Task GetDeviceResource_StoredResource_ReturnsTheCreatedContentLocation(
        string type,
        string collection,
        string fields
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, location) = await CreateDeviceResourceAsync(
            collection,
            MetadataDeviceInput(type, fields),
            cancellationToken);

        // Act
        using var read = await SendAsync(HttpMethod.Get, collection + "/" + id, DeviceActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(
            location.AbsoluteUri,
            Assert.IsType<Uri>(read.Content.Headers.ContentLocation, exactMatch: false)
                .AbsoluteUri);
    }

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""", "displayName")]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, "applicationName")]
    public async Task GetDeviceResource_ProjectionWithoutTheId_StillReturnsTheId(
        string type,
        string collection,
        string fields,
        string selected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateDeviceResourceAsync(collection, MetadataDeviceInput(type, fields), cancellationToken);

        // Act
        using var projected = await SendAsync(
            HttpMethod.Get,
            collection + "/" + id + "?attributes=" + selected,
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, projected.StatusCode);
        using var narrow = await ReadAsync(projected, cancellationToken);
        Assert.Equal(
            id,
            narrow
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""", true, 1)]
    [InlineData("Device", "Devices", """{"active":true}""", false, 0)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, true, 1)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, false, 0)]
    public async Task GetDeviceResources_IdFilter_MatchesOnlyTheExactId(
        string type,
        string collection,
        string fields,
        bool exactCase,
        int found
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateDeviceResourceAsync(collection, MetadataDeviceInput(type, fields), cancellationToken);
        var candidate = exactCase
            ? id
            : id.ToUpperInvariant();

        var filter = Uri.EscapeDataString("id eq " + JsonSerializer.Serialize(candidate));

        // Act
        using var search = await SendAsync(
            HttpMethod.Get,
            collection + "?startIndex=1&filter=" + filter,
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var page = await ReadAsync(search, cancellationToken);
        Assert.Equal(
            found,
            page
                .RootElement
                .GetProperty("Resources")
                .GetArrayLength());
    }

    private static string MetadataDeviceInput(
        string type,
        string fields
    )
    {
        var attributes = Assert.IsType<Dictionary<string, JsonElement>>(
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(fields),
            exactMatch: false);

        attributes.Add(
            "schemas",
            JsonSerializer.SerializeToElement(new[] { "urn:ietf:params:scim:schemas:core:2.0:" + type }));

        return JsonSerializer.Serialize(attributes);
    }

    public sealed class DeviceMetadataClockTests
    {
        private static readonly DateTimeOffset s_now = new(
            2026,
            1,
            2,
            3,
            4,
            5,
            TimeSpan.Zero);

        [Theory]
        [InlineData("Device", "Devices", """{"active":true}""")]
        [InlineData("EndpointApp", "EndpointApps", CollectorApp)]
        public async Task PostDeviceResource_ProviderClock_StampsCreatedAndLastModifiedWithTheClockTime(
            string type,
            string collection,
            string fields
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests();
            host._clock = new FixedClock(s_now);
            await host.InitializeAsync();

            // Act
            using var created = await host.SendAsync(
                HttpMethod.Post,
                collection,
                DeviceActor,
                MetadataDeviceInput(type, fields),
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var body = await ReadAsync(created, cancellationToken);
            var meta = body.RootElement.GetProperty("meta");
            Assert.Equal(
                s_now,
                meta
                    .GetProperty("created")
                    .GetDateTimeOffset());

            Assert.Equal(
                s_now,
                meta
                    .GetProperty("lastModified")
                    .GetDateTimeOffset());
        }

        private sealed class FixedClock : TimeProvider
        {
            private readonly DateTimeOffset _now;

            public FixedClock(
                DateTimeOffset now
            )
            {
                _now = now;
            }

            public override DateTimeOffset GetUtcNow() => _now;
        }
    }
}
