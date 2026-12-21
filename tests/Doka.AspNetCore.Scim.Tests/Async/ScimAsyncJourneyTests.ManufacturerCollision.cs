using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string BleDevice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device",
        "urn:ietf:params:scim:schemas:extension:ble:2.0:Device"],"active":true,
         "urn:ietf:params:scim:schemas:extension:ble:2.0:Device":{"deviceMacAddress":"12:34:56:78:90:AF",
         "versionSupport":["5.4"],
         "pairingMethods":["urn:ietf:params:scim:schemas:extension:pairingNull:2.0:Device"]}}
        """;

    [Fact]
    public async Task PostBulk_TwoDevicesWithTheSameUniqueAddress_CreatesOneAndRejectsTheOtherWithUniqueness()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var batch = await SendAsync(HttpMethod.Post, "Bulk", DuplicateDeviceBulk(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        var results = BulkParts(await ReadAsync(batch, cancellationToken));
        Assert.Single(results, item => PartStatus(item) == "201");
        var rejected = Assert.Single(results, item => PartStatus(item) == "409");
        Assert.Equal(
            "uniqueness",
            rejected
                .GetProperty("response")
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task PostBulk_ManufacturerCollision_DoesNotDiscloseTheCreatedDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var batch = await SendAsync(HttpMethod.Post, "Bulk", DuplicateDeviceBulk(), cancellationToken);

        // Assert
        var results = BulkParts(await ReadAsync(batch, cancellationToken));
        var id = CreatedPartId(results);
        var rejected = Assert.Single(results, item => PartStatus(item) == "409");
        Assert.DoesNotContain(id, rejected.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsyncResult_DeferredManufacturerCollision_CompletesWithUniquenessWithoutDisclosingTheDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, txn) = await CreateDeviceAndAcceptItsDuplicateAsync(cancellationToken);

        // Act
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
        var outcome = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "409",
            outcome
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "uniqueness",
            outcome
                .GetProperty("response")
                .GetProperty("scimType")
                .GetString());

        Assert.DoesNotContain(id, outcome.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostDevice_BulkAndDeferredManufacturerCollisions_JournalOnlyTheCreatedDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, txn) = await CreateDeviceAndAcceptItsDuplicateAsync(cancellationToken);

        // Act
        await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        Assert.Equal(
            1,
            await di
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private static string DuplicateDeviceBulk() => JsonSerializer.Serialize(
        new
        {
            schemas = s_bulkSchema,
            Operations = s_deviceParts.Select(bulkId => new
            {
                method = "POST",
                path = "/Devices",
                bulkId,
                data = JsonSerializer.Deserialize<JsonElement>(BleDevice),
            }),
        });

    private static JsonElement[] BulkParts(
        JsonElement response
    ) => response
        .GetProperty("Operations")
        .EnumerateArray()

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string? PartStatus(
        JsonElement part
    ) => part
        .GetProperty("status")
        .GetString();

    private static string CreatedPartId(
        JsonElement[] parts
    ) => Assert.IsType<string>(
        parts
            .Single(item => PartStatus(item) == "201")
            .GetProperty("response")
            .GetProperty("id")
            .GetString(),
        exactMatch: false);

    private async Task<(string Id, string Txn)> CreateDeviceAndAcceptItsDuplicateAsync(
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        using var batch = await SendAsync(HttpMethod.Post, "Bulk", DuplicateDeviceBulk(), cancellationToken);
        RequireOutcome(HttpStatusCode.OK, batch.StatusCode);
        var id = CreatedPartId(BulkParts(await ReadAsync(batch, cancellationToken)));
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Devices",
            new AsyncSend(BleDevice) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);

        return (id, pending
            .Headers
            .GetValues("Set-Txn")
            .Single());
    }
}
