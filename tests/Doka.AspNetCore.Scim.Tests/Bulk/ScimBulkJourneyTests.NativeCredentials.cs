namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string Ble = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";
    private const string PassKey = ScimSchemaUris.PairingPassKey;

    private const string EndpointEnrollment = """
        {"method":"POST","bulkId":"endpoint","path":"/EndpointApps",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:EndpointApp"],"applicationName":"gateway",
        "applicationType":"deviceControl"}}
        """;

    private static readonly string s_pairingDevice = $$$$"""
        {"method":"POST","path":"/Devices","bulkId":"sensor","data":{"schemas":["{{{{ScimDeviceSchemas.Device.Id}}}}",
        "{{{{Ble}}}}"],"active":true,
         "{{{{Ble}}}}":{"deviceMacAddress":"02:00:00:00:00:01","versionSupport":["5.4"],
         "pairingMethods":["{{{{PassKey}}}}"],"{{{{PassKey}}}}":{"key":123456} } } }
        """;

    [Fact]
    public async Task PostBulk_EnrollmentOverSecureTransportWithCurrentGrants_DeliversTheTokenOutsideMappingAndJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(true);
        await using var host = await BulkHost.StartNativeAsync(capture, true, true, cancellationToken);
        host.Client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        // Act
        using var created = await host.PostAsync(EndpointEnrollment, cancellationToken);
        var parts = created
            .Operations
            .EnumerateArray()
            .ToArray();

        var history = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimJournalEntry>()
                .Select(item => EF.Property<string?>(item, "ReleasedValues"))
                .SingleAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, created.Status);
        var part = Assert.Single(parts);
        var document = part.GetProperty("response");
        var clientToken = Assert.IsType<string>(Text(document, "clientToken"), exactMatch: false);
        Assert.Equal("201", Text(part, "status"));
        Assert.Equal(
            32,
            Convert.FromBase64String(clientToken)
                .Length);

        Assert.Equal(Text(document.GetProperty("meta"), "version"), Text(part, "version"));
        var exported = Assert.Single(capture.Exports);
        Assert.False(exported.TryGetProperty("clientToken", out _));
        Assert.DoesNotContain(clientToken, history, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetEndpointApp_AfterBulkEnrollment_ReturnsTheDeliveredTokenAtTheBulkVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(true);
        await using var host = await BulkHost.StartNativeAsync(capture, true, true, cancellationToken);
        host.Client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        using var created = await host.ArrangeStatusesAsync(EndpointEnrollment, s_createdOnce, cancellationToken);
        var part = created
            .RootElement
            .GetProperty("Operations")[0];

        var document = part.GetProperty("response");

        // Act
        using var fetched = await host.Client.GetAsync("EndpointApps/" + Text(document, "id"), cancellationToken);
        using var direct = JsonDocument.Parse(await fetched.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(Text(document, "clientToken"), Text(direct.RootElement, "clientToken"));
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(fetched.Headers.ETag, exactMatch: false)
                .ToString(),
            Text(part, "version"));
    }

    [Fact]
    public async Task PostBulk_PatchAfterEnrollment_ReturnsTheDeliveredTokenWithoutExportingIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(true);
        await using var host = await BulkHost.StartNativeAsync(capture, true, true, cancellationToken);
        host.Client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        using var created = await host.ArrangeStatusesAsync(EndpointEnrollment, s_createdOnce, cancellationToken);
        var document = created
            .RootElement
            .GetProperty("Operations")[0]
            .GetProperty("response");

        var id = Text(document, "id");
        await host.ArrangeGetAsync("EndpointApps/" + id, cancellationToken);

        // Act
        using var changed = await host.PostAsync(
            $$$"""
            {"method":"PATCH","path":"/EndpointApps/{{{id}}}",
            "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"applicationName","value":"renamed gateway"}]}}
            """,
            cancellationToken);

        var parts = changed
            .Operations
            .EnumerateArray()
            .ToArray();

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        var updated = Assert.Single(parts);
        var updatedBody = updated.GetProperty("response");
        Assert.Equal("200", Text(updated, "status"));
        Assert.Equal(Text(document, "clientToken"), Text(updatedBody, "clientToken"));
        Assert.Equal("renamed gateway", Text(updatedBody, "applicationName"));
        Assert.Equal(Text(updated, "version"), Text(updatedBody.GetProperty("meta"), "version"));
        Assert.All(capture.Exports, value => Assert.False(value.TryGetProperty("clientToken", out _)));
    }

    [Fact]
    public async Task PostBulk_EnrollmentOverAnUnconfirmedTransport_Returns403WithoutDelivery()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(true);
        await using var host = await BulkHost.StartNativeAsync(capture, false, true, cancellationToken);

        // Act
        using var created = await host.PostAsync(EndpointEnrollment, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, created.Status);
        Assert.Empty(capture.Exports);
        Assert.Equal(0, journal);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task PostBulk_EnrollmentWithoutSecureTransportChannelOrCredentialRight_Returns403WithoutDelivery(
        bool channel,
        bool credentialRight
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(credentialRight);
        await using var host = await BulkHost.StartNativeAsync(capture, true, channel, cancellationToken);
        host.Client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        // Act
        using var created = await host.PostAsync(EndpointEnrollment, cancellationToken);
        var parts = created
            .Operations
            .EnumerateArray()
            .ToArray();

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, created.Status);
        var part = Assert.Single(parts);
        Assert.Equal("403", Text(part, "status"));
        Assert.False(
            part
                .GetProperty("response")
                .TryGetProperty("clientToken", out _));

        Assert.Empty(capture.Exports);
        Assert.Equal(0, journal);
    }

    [Fact]
    public async Task PostBulk_PairingValueWithTheQualifiedChannel_ReturnsTheKeyWithoutExportingIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(true);
        await using var host = await BulkHost.StartNativeAsync(capture, true, true, cancellationToken);

        // Act
        using var response = await host.PostAsync(s_pairingDevice, cancellationToken);
        var parts = response
            .Operations
            .EnumerateArray()
            .ToArray();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.Status);
        var result = Assert.Single(parts);
        var fields = result
            .GetProperty("response")
            .GetProperty(Ble);

        Assert.Equal("201", Text(result, "status"));
        Assert.True(fields.TryGetProperty(PassKey, out var pairing));
        Assert.Equal(
            123456,
            pairing
                .GetProperty("key")
                .GetInt32());

        Assert.DoesNotContain(
            "123456",
            Assert
                .Single(capture.Exports)
                .GetRawText(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostBulk_PairingValueWithoutTheQualifiedChannel_WithholdsTheKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(true);
        await using var host = await BulkHost.StartNativeAsync(capture, true, false, cancellationToken);

        // Act
        using var response = await host.PostAsync(s_pairingDevice, cancellationToken);
        var parts = response
            .Operations
            .EnumerateArray()
            .ToArray();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.Status);
        var result = Assert.Single(parts);
        var fields = result
            .GetProperty("response")
            .GetProperty(Ble);

        Assert.Equal("201", Text(result, "status"));
        Assert.False(fields.TryGetProperty(PassKey, out _));
        Assert.DoesNotContain(
            "123456",
            Assert
                .Single(capture.Exports)
                .GetRawText(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("clientToken")]
    [InlineData("certificateInfo.subjectName")]
    public async Task PostBulk_NativeRecipientGrantRevokedAfterTheEarlierOperation_Returns503WithoutTheEnvelope(
        string? enrollmentField
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capture = new NativeDelivery(true);
        await using var host = await BulkHost.StartNativeAsync(capture, true, true, cancellationToken);
        var isolation = host.Isolation;
        isolation.AllowGroup = true;
        isolation.OnGroupAuthorization = () =>
        {
            if (capture.Exports.Count == 0)
            {
                return;
            }

            if (enrollmentField is null)
            {
                capture.Allowed = false;
            }
            else
            {
                isolation.HiddenEnrollmentField = enrollmentField;
            }
        };

        var certificateField = enrollmentField == "certificateInfo.subjectName"
            ? """, "certificateInfo":{"subjectName":"collector.example"}"""
            : "";

        var request = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","bulkId":"endpoint","path":"/EndpointApps",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:EndpointApp"],"applicationName":"gateway",
            "applicationType":"deviceControl"{{{certificateField}}}}},
            {"method":"POST","bulkId":"group","path":"/Groups",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"operators"}}]}
            """;

        using var content = new StringContent(request, Encoding.UTF8, "application/scim+json");

        // Act
        using var response = await host.Client.PostAsync("Bulk", content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("clientToken", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Operations", body, StringComparison.Ordinal);
        Assert.True(
            Assert.IsType<CacheControlHeaderValue>(response.Headers.CacheControl, exactMatch: false)
                .NoStore);

        Assert.Equal(2, journal);
        Assert.Equal(2, capture.Exports.Count);
    }
}
