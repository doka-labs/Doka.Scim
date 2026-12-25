namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string DppSchema = "urn:ietf:params:scim:schemas:extension:dpp:2.0:Device";

    private const string DppExampleKey =
        "MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgADURzxmttZoIRIPWGoQMV00XHWCAQIhXruVWOz0NjlkIA=";

    private const string MinimalDppDevice = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{DppSchema}}}"],"active":true,
         "{{{DppSchema}}}":{"dppVersion":2,"bootstrapKey":"{{{DppExampleKey}}}"}}
        """;

    private const string FullDppDevice = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{{DppSchema}}}"],"active":true,
         "{{{DppSchema}}}":{"dppVersion":2,"bootstrappingMethod":["QR"],"bootstrapKey":"{{{DppExampleKey}}}",
         "deviceMacAddress":"2C:54:91:88:C9:F2","classChannel":["81/1","115/36"],"serialNumber":"4774LH2b4044"}}
        """;

    private const string DppUpdatePatch = $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"{{{DppSchema}}}:dppVersion","value":3},
         {"op":"replace","path":"{{{DppSchema}}}:classChannel","value":["81/6"]},
         {"op":"add","path":"{{{DppSchema}}}:bootstrappingMethod","value":["NFC"]}]}
        """;

    [Theory]
    [InlineData("dppVersion", "\"2\"")]
    [InlineData("classChannel", "[\"81-6\"]")]
    [InlineData("deviceMacAddress", "\"2C549188C9F2\"")]
    [InlineData("serialNumber", "\"ABC/123\"")]
    public async Task PatchDppDevice_InvalidAttribute_Returns400WithoutDisclosingTheBootstrapKey(
        string field,
        string jsonValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDppDeviceAsync(MinimalDppDevice, cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Patch,
            path,
            DeviceActor,
            InvalidDppPatch(field, jsonValue),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.DoesNotContain(DppExampleKey, error.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    // WHY: Rollback contract: the earlier valid operation in the refused patch must not be committed, so the stored
    // credential, the version, the active state and the journal stay as they were.
    [Theory]
    [InlineData("dppVersion", "\"2\"")]
    [InlineData("classChannel", "[\"81-6\"]")]
    [InlineData("deviceMacAddress", "\"2C549188C9F2\"")]
    [InlineData("serialNumber", "\"ABC/123\"")]
    public async Task PatchDppDevice_InvalidAttribute_KeepsCredentialVersionAndJournal(
        string field,
        string jsonValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDppDeviceAsync(MinimalDppDevice, cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, DeviceActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        var credentials = db
            .Set<ScimDeviceCredentialRecord>()
            .AsNoTracking();

        var original = await credentials.SingleAsync(cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Patch,
            path,
            DeviceActor,
            InvalidDppPatch(field, jsonValue),
            cancellationToken);

        // Assert
        using var current = await SendAsync(HttpMethod.Get, path, DeviceActor, cancellationToken);
        Assert.Equal(before.Headers.ETag, current.Headers.ETag);
        using var read = await ReadAsync(current, cancellationToken);
        Assert.True(
            read
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(original.Ciphertext, (await credentials.SingleAsync(cancellationToken)).Ciphertext);
        Assert.Equal(
            1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Fact]
    public async Task PostDppDevice_PublicAttributes_ReturnsThemWithoutTheBootstrapKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Devices", DeviceActor, FullDppDevice, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        var extension = body.RootElement.GetProperty(DppSchema);
        Assert.False(extension.TryGetProperty("bootstrapKey", out _));
        Assert.Equal(
            2,
            extension
                .GetProperty("dppVersion")
                .GetInt32());

        Assert.Equal(
            "2C:54:91:88:C9:F2",
            extension
                .GetProperty("deviceMacAddress")
                .GetString());

        Assert.Equal(
            "4774LH2b4044",
            extension
                .GetProperty("serialNumber")
                .GetString());

        Assert.Equal(
            2,
            extension
                .GetProperty("classChannel")
                .GetArrayLength());

        Assert.Equal(
            "QR",
            Assert
                .Single(
                    extension
                        .GetProperty("bootstrappingMethod")
                        .EnumerateArray())
                .GetString());
    }

    [Fact]
    public async Task PatchDppDevice_PublicAttributes_ReturnsTheUpdateWithoutTheBootstrapKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDppDeviceAsync(FullDppDevice, cancellationToken);

        // Act
        using var changed = await SendAsync(HttpMethod.Patch, path, DeviceActor, DppUpdatePatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var updated = await ReadAsync(changed, cancellationToken);
        Assert.False(
            updated
                .RootElement
                .GetProperty(DppSchema)
                .TryGetProperty("bootstrapKey", out _));
    }

    [Fact]
    public async Task GetDppDevice_BootstrapKeySelected_ReturnsNeitherTheAttributeNorTheKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDppDeviceAsync(FullDppDevice, cancellationToken);

        // Act
        using var selected = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=id," + DppSchema + ":bootstrapKey",
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        using var privateField = await ReadAsync(selected, cancellationToken);
        Assert.Equal(
            path["Devices/".Length..],
            privateField
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.DoesNotContain(
            "bootstrapKey",
            privateField.RootElement.GetRawText(),
            StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(DppExampleKey, privateField.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetDppDevices_PublicAttributeFilterInAnotherCase_FindsTheUpdatedDeviceWithoutTheBootstrapKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDppDeviceAsync(FullDppDevice, cancellationToken);
        using var changed = await SendAsync(HttpMethod.Patch, path, DeviceActor, DppUpdatePatch, cancellationToken);
        const string filter = DppSchema
            + ":serialNumber eq \"4774lh2b4044\" and "
            + DppSchema
            + ":bootstrappingMethod eq \"nfc\" and "
            + DppSchema
            + ":classChannel eq \"81/6\"";

        // Act
        using var search = await SendAsync(
            HttpMethod.Get,
            "Devices?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var list = await ReadAsync(search, cancellationToken);
        var match = Assert.Single(
            list
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            path["Devices/".Length..],
            match
                .GetProperty("id")
                .GetString());

        var stored = match.GetProperty(DppSchema);
        Assert.False(stored.TryGetProperty("bootstrapKey", out _));
        Assert.Equal(
            3,
            stored
                .GetProperty("dppVersion")
                .GetInt32());

        Assert.Equal(
            "81/6",
            Assert
                .Single(
                    stored
                        .GetProperty("classChannel")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            2,
            stored
                .GetProperty("bootstrappingMethod")
                .GetArrayLength());
    }

    private static string InvalidDppPatch(
        string field,
        string jsonValue
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"active","value":false},
         {"op":"replace","path":"{{{DppSchema}}}:{{{field}}}","value":{{{jsonValue}}}}]}
        """;

    private async Task<string> CreateDppDeviceAsync(
        string body,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateDeviceResourceAsync("Devices", body, cancellationToken);

        return "Devices/" + id;
    }
}
