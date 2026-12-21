using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string BleSchema = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";
    private const string PassKeyPairing = "urn:ietf:params:scim:schemas:extension:pairingPassKey:2.0:Device";

    private const string PassKeyDevice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device",
        "urn:ietf:params:scim:schemas:extension:ble:2.0:Device"],"active":true,
         "urn:ietf:params:scim:schemas:extension:ble:2.0:Device":{"deviceMacAddress":"12:34:56:78:90:AF",
         "versionSupport":["5.4"],
         "pairingMethods":["urn:ietf:params:scim:schemas:extension:pairingPassKey:2.0:Device"],
         "urn:ietf:params:scim:schemas:extension:pairingPassKey:2.0:Device":{"key":123456}}}
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_BluetoothPassKeyCompletion_Returns201ListingOnlyThePassKeyMethod(
        bool allow
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        var encryption = ArrangePassKeyCompletion(recipient, allow);
        var route = await AcceptPassKeyDeviceAsync(cancellationToken);

        // Act
        var completed = await ReadEncryptedCompletionAsync(encryption, route, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completed
                .GetProperty("status")
                .GetString());

        var resource = completed.GetProperty("response");
        var bluetooth = resource.GetProperty(BleSchema);
        Assert.Equal(
            PassKeyPairing,
            Assert
                .Single(
                    bluetooth
                        .GetProperty("pairingMethods")
                        .EnumerateArray())
                .GetString());

        Assert.False(resource.TryGetProperty(PassKeyPairing, out _));
        Assert.False(bluetooth.TryGetProperty("key", out _));
    }

    [Theory]
    [InlineData(true, 123456)]
    [InlineData(false, null)]
    public async Task GetAsyncResult_BluetoothPassKeyCompletion_ReleasesThePassKeyOnlyWhenAuthorized(
        bool allow,
        int? key
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        var encryption = ArrangePassKeyCompletion(recipient, allow);
        var route = await AcceptPassKeyDeviceAsync(cancellationToken);

        // Act
        var completed = await ReadEncryptedCompletionAsync(encryption, route, cancellationToken);

        // Assert
        var bluetooth = completed
            .GetProperty("response")
            .GetProperty(BleSchema);

        Assert.Equal(
            key,
            bluetooth.TryGetProperty(PassKeyPairing, out var method) && method.TryGetProperty("key", out var released)
                ? released.GetInt32()
                : null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetDevice_AfterTheBluetoothPassKeyCompletion_ReturnsThePassKey(
        bool allow
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        var encryption = ArrangePassKeyCompletion(recipient, allow);
        var route = await AcceptPassKeyDeviceAsync(cancellationToken);
        var id = (await ReadEncryptedCompletionAsync(encryption, route, cancellationToken))
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        // Act
        using var direct = await SendAsync(HttpMethod.Get, "Devices/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        Assert.Equal(
            123456,
            (await ReadAsync(direct, cancellationToken))
            .GetProperty(BleSchema)
            .GetProperty(PassKeyPairing)
            .GetProperty("key")
            .GetInt32());
    }

    private ScimSetEncryption ArrangePassKeyCompletion(
        RSA recipient,
        bool allow
    )
    {
        var encryption = new ScimSetEncryption(new RsaSecurityKey(recipient));
        _authority.CompletionEncryption = encryption;
        _authority.CompletionFeedRevision = "pairing-feed-v1";
        _authority.CompletionCredentials = new ScimCompletionCredentials(
            "pairing-v1",
            field => allow
                && field is { SchemaId: PassKeyPairing, Attribute: "key", Grant.CompletionFeed.ReceiverId: "original" }
                && ReferenceEquals(field.Grant.Encryption, encryption));

        _authority.CanRun = true;

        return encryption;
    }

    private async Task<string> AcceptPassKeyDeviceAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Devices",
            new AsyncSend(PassKeyDevice) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        return "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single();
    }
}
