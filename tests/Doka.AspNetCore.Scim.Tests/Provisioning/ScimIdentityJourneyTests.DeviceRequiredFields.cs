namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string NoPairing = "urn:ietf:params:scim:schemas:extension:pairingNull:2.0:Device";
    private const string OutOfBandPairing = "urn:ietf:params:scim:schemas:extension:pairingOOB:2.0:Device";
    private const string PassKeyPairing = ScimSchemaUris.PairingPassKey;
    private const string BleAddress = "\"deviceMacAddress\":\"02:00:00:00:00:02\"";

    private const string OwnershipVoucher =
        "-----BEGIN OWNERSHIP VOUCHER-----\\nAQID\\n-----END OWNERSHIP VOUCHER-----";

    private static readonly (string Extension, string Incomplete, string Complete, HttpStatusCode CompleteStatus)[]
        s_requiredFieldCases =
        [
            ("ble", $$"""{"versionSupport":["5.4"],"pairingMethods":["{{NoPairing}}"]}""",
                $$"""{{{BleAddress}},"versionSupport":["5.4"],"pairingMethods":""" + $$"""["{{NoPairing}}"]}""",
                HttpStatusCode.Created),
            ("dpp", $$"""{"bootstrapKey":"{{DppExampleKey}}"}""",
                $$"""{"dppVersion":2,"bootstrapKey":"{{DppExampleKey}}"}""", HttpStatusCode.Created),
            ("dpp", """{"dppVersion":2}""", $$"""{"dppVersion":2,"bootstrapKey":"{{DppExampleKey}}"}""",
                HttpStatusCode.Created),
            ("fido-device-onboard", "{}", $$"""{"fdoVoucher":"{{OwnershipVoucher}}"}""",
                HttpStatusCode.ServiceUnavailable),
            ("zigbee", """{"versionSupport":["3.0"]}""",
                $$"""{"deviceEui64Address":"{{ZigbeeAddress}}","versionSupport":["3.0"]}""", HttpStatusCode.Created),
            ("zigbee", $$"""{"deviceEui64Address":"{{ZigbeeAddress}}"}""",
                $$"""{"deviceEui64Address":"{{ZigbeeAddress}}","versionSupport":["3.0"]}""", HttpStatusCode.Created),
            ("ble",
                $$$"""{{{{BleAddress}}},"versionSupport":["5.4"],"pairingMethods":"""
                + $$$"""["{{{PassKeyPairing}}}"],"{{{PassKeyPairing}}}":{}}""",
                $$$"""{{{{BleAddress}}},"versionSupport":["5.4"],"pairingMethods":"""
                + $$$"""["{{{PassKeyPairing}}}"],"{{{PassKeyPairing}}}":{"key":42}}""", HttpStatusCode.Created),
            ("ble",
                $$$"""{{{{BleAddress}}},"versionSupport":["5.4"],"pairingMethods":"""
                + $$$"""["{{{OutOfBandPairing}}}"],"{{{OutOfBandPairing}}}":{"key":"k"}}""",
                $$$"""{{{{BleAddress}}},"versionSupport":["5.4"],"pairingMethods":"""
                + $$$"""["{{{OutOfBandPairing}}}"],"{{{OutOfBandPairing}}}":{"key":"k","randomNumber":7}}""",
                HttpStatusCode.Created),
            ("ble",
                $$$"""{{{{BleAddress}}},"versionSupport":["5.4"],"pairingMethods":"""
                + $$$"""["{{{OutOfBandPairing}}}"],"{{{OutOfBandPairing}}}":{"randomNumber":7}}""",
                $$$"""{{{{BleAddress}}},"versionSupport":["5.4"],"pairingMethods":"""
                + $$$"""["{{{OutOfBandPairing}}}"],"{{{OutOfBandPairing}}}":{"key":"k","randomNumber":7}}""",
                HttpStatusCode.Created),
        ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> IncompleteDeviceExtensions => new(
        s_requiredFieldCases.Select(item => (item.Extension, item.Incomplete)));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, HttpStatusCode> CompleteDeviceExtensions => new(
        s_requiredFieldCases.Select(item => (item.Extension, item.Complete, item.CompleteStatus)));

    [Theory]
    [MemberData(nameof(IncompleteDeviceExtensions))]
    public async Task PostDevice_ExtensionWithoutARequiredAttribute_Returns400InvalidValueWithoutResourceOrJournal(
        string extension,
        string incomplete
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            "Devices",
            DeviceActor,
            ExtendedDevice(extension, incomplete),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            "The resource does not satisfy its schema.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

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

    [Theory]
    [MemberData(nameof(CompleteDeviceExtensions))]
    public async Task PostDevice_ExtensionWithEveryRequiredAttribute_PassesSchemaValidation(
        string extension,
        string complete,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Devices",
            DeviceActor,
            ExtendedDevice(extension, complete),
            cancellationToken);

        // Assert
        Assert.Equal(status, accepted.StatusCode);
    }

    private static string ExtendedDevice(
        string extension,
        string fields
    )
    {
        var schema = "urn:ietf:params:scim:schemas:extension:" + extension + ":2.0:Device";

        return $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device","{{schema}}"],"active":true,
            "{{schema}}":{{fields}}}
            """;
    }
}
