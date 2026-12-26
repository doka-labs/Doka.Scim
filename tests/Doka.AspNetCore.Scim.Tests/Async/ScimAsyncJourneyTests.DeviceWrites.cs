using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string DirectWrite = "direct";
    private const string BulkWrite = "bulk";
    private const string AsyncWrite = "async";
    private const string JustWorksPairing = "urn:ietf:params:scim:schemas:extension:pairingJustWorks:2.0:Device";

    private const string JustWorksAsyncDevice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device",
        "urn:ietf:params:scim:schemas:extension:ble:2.0:Device"],"active":true,
         "urn:ietf:params:scim:schemas:extension:ble:2.0:Device":{"deviceMacAddress":"12:34:56:78:90:AE",
         "versionSupport":["5.4"],
         "pairingMethods":["urn:ietf:params:scim:schemas:extension:pairingJustWorks:2.0:Device"],
         "urn:ietf:params:scim:schemas:extension:pairingJustWorks:2.0:Device":{"key":null}}}
        """;

    [Theory]
    [InlineData(DirectWrite)]
    [InlineData(BulkWrite)]
    [InlineData(AsyncWrite)]
    public async Task WriteDevice_PassKeyPatched_StoresTheSealedKeyUnderOneNewRevision(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        var id = await StoreDeviceAsync(PassKeyDevice, cancellationToken);

        // Act
        await PatchDeviceAsync(
            path,
            id,
            $$"""{"op":"replace","path":"{{PassKeyPairing}}:key","value":654321}""",
            cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, "Devices/" + id, cancellationToken);
        Assert.Equal(
            654321,
            (await ReadAsync(read, cancellationToken))
            .GetProperty(BleSchema)
            .GetProperty(PassKeyPairing)
            .GetProperty("key")
            .GetInt32());

        var journal = await DeviceJournalAsync(id, cancellationToken);
        Assert.Equal([1L, 2L], journal.Select(entry => entry.Revision));
        Assert.All(
            journal,
            entry => Assert.DoesNotContain("654321", JsonSerializer.Serialize(entry), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(BulkWrite)]
    [InlineData(AsyncWrite)]
    public async Task WriteDevice_JustWorksDevice_StoresTheNullKey(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        var id = await CreateDeviceAsync(path, JustWorksAsyncDevice, cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, "Devices/" + id, cancellationToken);
        Assert.Equal(
            JsonValueKind.Null,
            (await ReadAsync(read, cancellationToken))
            .GetProperty(BleSchema)
            .GetProperty(JustWorksPairing)
            .GetProperty("key")
            .ValueKind);
    }

    [Theory]
    [InlineData(DirectWrite)]
    [InlineData(BulkWrite)]
    [InlineData(AsyncWrite)]
    public async Task WriteDevice_JustWorksKeySetToNullAgain_WritesNoRevisionAndNoJournalEntry(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        var id = await StoreDeviceAsync(JustWorksAsyncDevice, cancellationToken);

        // Act
        await PatchDeviceAsync(
            path,
            id,
            $$"""{"op":"replace","path":"{{JustWorksPairing}}:key","value":null}""",
            cancellationToken);

        // Assert
        var entry = Assert.Single(await DeviceJournalAsync(id, cancellationToken));
        Assert.Equal(1, entry.Revision);
    }

    [Theory]
    [InlineData(DirectWrite, ScimEnterpriseReferenceDisposition.Restrict, "409")]
    [InlineData(BulkWrite, ScimEnterpriseReferenceDisposition.Restrict, "409")]
    [InlineData(AsyncWrite, ScimEnterpriseReferenceDisposition.Restrict, "409")]
    [InlineData(DirectWrite, ScimEnterpriseReferenceDisposition.Clean, "204")]
    [InlineData(BulkWrite, ScimEnterpriseReferenceDisposition.Clean, "204")]
    [InlineData(AsyncWrite, ScimEnterpriseReferenceDisposition.Clean, "204")]
    public async Task DeleteEndpointApp_DeviceStillReferencesIt_FollowsTheReferencePolicy(
        string path,
        ScimEnterpriseReferenceDisposition disposition,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (app, device) = await ArrangeReferencedAppAsync(disposition, cancellationToken);

        // Act
        var status = await DeleteAppAsync(path, app, cancellationToken);

        // Assert
        Assert.Equal(expected, status);
        using var read = await SendAsync(HttpMethod.Get, "EndpointApps/" + app, cancellationToken);
        Assert.Equal(
            expected == "204"
                ? HttpStatusCode.NotFound
                : HttpStatusCode.OK,
            read.StatusCode);

        Assert.Equal(expected == "409", (await ReferencedAppsAsync(device, cancellationToken)).Contains(app));
    }

    private static string PatchOf(
        string operation
    ) => $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operation}}]}""";

    private static string BulkOf(
        string method,
        string path,
        string? data
    )
    {
        var operation = new JsonObject
        {
            ["method"] = method,
            ["path"] = path,
        };

        if (method == "POST")
        {
            operation["bulkId"] = "device";
        }

        if (data is not null)
        {
            operation["data"] = JsonNode.Parse(data);
        }

        return new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:BulkRequest"),
            ["Operations"] = new JsonArray(operation),
        }.ToJsonString();
    }

    /// <summary>Sends one write directly, as a bulk part or asynchronously, and returns its own status.</summary>
    private async Task<string> WriteAsync(
        string path,
        HttpMethod method,
        string target,
        string? body,
        CancellationToken cancellationToken
    )
    {
        if (path == BulkWrite)
        {
            using var batch = await SendAsync(
                HttpMethod.Post,
                "Bulk",
                BulkOf(method.Method, "/" + target, body),
                cancellationToken);

            RequireOutcome(HttpStatusCode.OK, batch.StatusCode);

            return PartStatus(
                    BulkParts(await ReadAsync(batch, cancellationToken))
                        .Single())
                ?? string.Empty;
        }

        using var response = await SendAsync(
            method,
            target,
            new AsyncSend(body) { Async = path == AsyncWrite },
            cancellationToken);

        if (path == DirectWrite)
        {
            return ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
        }

        RequireOutcome(HttpStatusCode.Accepted, response.StatusCode);
        var transaction = response
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var claims = ScimSetCodec.Verify(
            await ResultAsync("AsyncResults/" + transaction, cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        return claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString()
            ?? string.Empty;
    }

    private async Task PatchDeviceAsync(
        string path,
        string id,
        string operation,
        CancellationToken cancellationToken
    ) => RequireOutcome(
        "200",
        await WriteAsync(path, HttpMethod.Patch, "Devices/" + id, PatchOf(operation), cancellationToken));

    private Task<string> StoreDeviceAsync(
        string device,
        CancellationToken cancellationToken
    ) => CreateDeviceAsync(DirectWrite, device, cancellationToken);

    /// <summary>Creates the only device of the case and returns its id.</summary>
    private async Task<string> CreateDeviceAsync(
        string path,
        string device,
        CancellationToken cancellationToken
    )
    {
        RequireOutcome("201", await WriteAsync(path, HttpMethod.Post, "Devices", device, cancellationToken));
        using var list = await SendAsync(HttpMethod.Get, "Devices", cancellationToken);

        return (await ReadAsync(list, cancellationToken))
            .GetProperty("Resources")
            .EnumerateArray()
            .Single()
            .GetProperty("id")
            .GetString()
            ?? string.Empty;
    }

    private async Task<ScimJournalEntry[]> DeviceJournalAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Where(entry => entry.ResourceId == id)
            .OrderBy(entry => entry.Revision)
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>Starts a host with the reference policy and stores a device that references two apps.</summary>
    private async Task<(string App, string Device)> ArrangeReferencedAppAsync(
        ScimEnterpriseReferenceDisposition disposition,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimEnterpriseEndpointResolver, TelemetryRoute>();
                    builder.Services.AddSingleton<IScimEnterpriseReferenceDeletion>(new ReferencePolicy(disposition));
                },
            },
            cancellationToken);

        _authority.CanRun = true;
        List<string> apps = [];
        foreach (var _ in s_deviceParts)
        {
            using var enrolled = await SendAsync(
                HttpMethod.Post,
                "EndpointApps",
                ControlsEndpointApp(),
                cancellationToken);

            RequireOutcome(HttpStatusCode.Created, enrolled.StatusCode);
            apps.Add(
                (await ReadAsync(enrolled, cancellationToken))
                .GetProperty("id")
                .GetString()
                ?? string.Empty);
        }

        var device = await StoreDeviceAsync(
            $$$"""
            {"schemas":["{{{ScimSchemaUris.Device}}}","{{{ScimSchemaUris.EndpointApplications}}}"],"active":true,
             "{{{ScimSchemaUris.EndpointApplications}}}":
              {"applications":[{"value":"{{{apps[0]}}}"},{"value":"{{{apps[1]}}}"}]}}
            """,
            cancellationToken);

        return (apps[0], device);
    }

    private Task<string> DeleteAppAsync(
        string path,
        string app,
        CancellationToken cancellationToken
    ) => WriteAsync(path, HttpMethod.Delete, "EndpointApps/" + app, null, cancellationToken);

    private async Task<string?[]> ReferencedAppsAsync(
        string device,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, "Devices/" + device, cancellationToken);

        return (await ReadAsync(read, cancellationToken))
            .GetProperty(ScimSchemaUris.EndpointApplications)
            .GetProperty("applications")
            .EnumerateArray()
            .Select(entry => entry
                .GetProperty("value")
                .GetString())
            .ToArray();
    }

    private sealed class ReferencePolicy : IScimEnterpriseReferenceDeletion
    {
        private readonly ScimEnterpriseReferenceDisposition _disposition;

        public ReferencePolicy(
            ScimEnterpriseReferenceDisposition disposition
        )
        {
            _disposition = disposition;
        }

        public ScimEnterpriseReferenceDisposition GetDisposition(
            ScimProvisioningScope scope,
            string endpointApplicationId
        ) => _disposition;

        public ScimProvisioningScope AuthorizeCleanup(
            ScimProvisioningScope requester,
            string endpointApplicationId,
            string deviceId
        ) => new ScimProvisioningScope(requester.TenantId, requester.SourceId, requester.ActorId).WithReferenceCatalog(
            new ScimResourceCatalog([ScimDeviceResourceTypes.Device, ScimDeviceResourceTypes.EndpointApp]));
    }
}
