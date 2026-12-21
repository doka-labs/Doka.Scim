namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string DeviceActor = "cache";
    private const string ClientExternalId = "Client-42";

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""")]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp)]
    public async Task PostDeviceResource_ClientSuppliedIdAndMeta_AssignsServerIdentityAndMeta(
        string type,
        string collection,
        string fields
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var input = ClientCorrelatedDeviceInput(type, fields);

        // Act
        using var created = await SendAsync(HttpMethod.Post, collection, DeviceActor, input, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var first = await ReadAsync(created, cancellationToken);
        var id = first
            .RootElement
            .GetProperty("id")
            .GetString();

        Assert.False(string.IsNullOrEmpty(id));
        Assert.NotEqual("client-selected", id);
        var location = Assert.IsType<Uri>(created.Headers.Location);
        Assert.EndsWith("/" + collection + "/" + id, location.AbsolutePath, StringComparison.Ordinal);
        var meta = first.RootElement.GetProperty("meta");
        Assert.Equal(
            type,
            meta
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            location.AbsoluteUri,
            meta
                .GetProperty("location")
                .GetString());

        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(created.Headers.ETag, exactMatch: false)
                .ToString(),
            meta
                .GetProperty("version")
                .GetString());

        Assert.Equal(
            ClientExternalId,
            first
                .RootElement
                .GetProperty("externalId")
                .GetString());
    }

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""")]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp)]
    public async Task PostDeviceResource_SameExternalIdTwice_CreatesASecondResource(
        string type,
        string collection,
        string fields
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var input = ClientCorrelatedDeviceInput(type, fields);
        var (firstId, _) = await CreateDeviceResourceAsync(collection, input, cancellationToken);

        // Act
        using var duplicate = await SendAsync(HttpMethod.Post, collection, DeviceActor, input, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, duplicate.StatusCode);
        using var second = await ReadAsync(duplicate, cancellationToken);
        Assert.NotEqual(
            firstId,
            second
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""")]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp)]
    public async Task PatchDeviceResource_ExternalIdChanged_KeepsServerIdentityAndRenewsTheVersion(
        string type,
        string collection,
        string fields
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var input = ClientCorrelatedDeviceInput(type, fields);
        using var created = await SendAsync(HttpMethod.Post, collection, DeviceActor, input, cancellationToken);
        using var first = await ReadAsync(created, cancellationToken);
        var id = first
            .RootElement
            .GetProperty("id")
            .GetString();

        var path = collection + "/" + id;
        var meta = first.RootElement.GetProperty("meta");

        // Act
        using var changed = await PatchClientExternalIdAsync(path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var reloaded = await SendAsync(HttpMethod.Get, path, DeviceActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, reloaded.StatusCode);
        using var stored = await ReadAsync(reloaded, cancellationToken);
        Assert.Equal(
            id,
            stored
                .RootElement
                .GetProperty("id")
                .GetString());

        var next = stored.RootElement.GetProperty("meta");
        Assert.Equal(
            meta
                .GetProperty("created")
                .GetDateTimeOffset(),
            next
                .GetProperty("created")
                .GetDateTimeOffset());

        Assert.True(
            next
                .GetProperty("lastModified")
                .GetDateTimeOffset()
            >= meta
                .GetProperty("lastModified")
                .GetDateTimeOffset());

        Assert.Equal(
            Assert.IsType<Uri>(created.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            next
                .GetProperty("location")
                .GetString());

        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(reloaded.Headers.ETag, exactMatch: false)
                .ToString(),
            next
                .GetProperty("version")
                .GetString());

        Assert.NotEqual(created.Headers.ETag, reloaded.Headers.ETag);
    }

    [Theory]
    [InlineData("Device", "Devices", """{"active":true}""", ClientExternalId, 0)]
    [InlineData("Device", "Devices", """{"active":true}""", "client-42", 1)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, ClientExternalId, 0)]
    [InlineData("EndpointApp", "EndpointApps", CollectorApp, "client-42", 1)]
    public async Task GetDeviceResources_ExternalIdFilter_FindsOnlyTheCaseExactMatch(
        string type,
        string collection,
        string fields,
        string externalId,
        int matched
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var input = ClientCorrelatedDeviceInput(type, fields);
        var (changedId, _) = await CreateDeviceResourceAsync(collection, input, cancellationToken);
        var (unchangedId, _) = await CreateDeviceResourceAsync(collection, input, cancellationToken);
        using var changed = await PatchClientExternalIdAsync(collection + "/" + changedId, cancellationToken);
        var filter = Uri.EscapeDataString("externalId eq " + JsonSerializer.Serialize(externalId));

        // Act
        using var search = await SendAsync(
            HttpMethod.Get,
            collection + "?attributes=externalId&filter=" + filter,
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var result = await ReadAsync(search, cancellationToken);
        var item = Assert.Single(
            result
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        string?[] candidates = [unchangedId, changedId];
        Assert.Equal(
            candidates[matched],
            item
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            externalId,
            item
                .GetProperty("externalId")
                .GetString());
    }

    private static string ClientCorrelatedDeviceInput(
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

        attributes.Add("id", JsonSerializer.SerializeToElement("client-selected"));
        attributes.Add("externalId", JsonSerializer.SerializeToElement(ClientExternalId));
        attributes.Add(
            "meta",
            JsonSerializer.SerializeToElement(
                new
                {
                    resourceType = "Group",
                    version = "client-selected",
                }));

        return JsonSerializer.Serialize(attributes);
    }

    private Task<(string Id, Uri Location)> CreateDeviceResourceAsync(
        string collection,
        string input,
        CancellationToken cancellationToken
    ) => CreateResourceAsync(collection, input, DeviceActor, cancellationToken);

    private async Task<(string Id, Uri Location)> CreateResourceAsync(
        string collection,
        string input,
        string actor,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, collection, actor, input, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);

        return (Assert.IsType<string>(
            body
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false), Assert.IsType<Uri>(created.Headers.Location, exactMatch: false));
    }

    private Task<HttpResponseMessage> PatchClientExternalIdAsync(
        string path,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        path,
        DeviceActor,
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"externalId",
        "value":"client-42"}]}
        """,
        cancellationToken);
}
