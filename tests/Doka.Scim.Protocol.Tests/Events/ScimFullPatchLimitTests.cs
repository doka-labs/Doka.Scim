using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Filters;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimFullPatchLimitTests
{
    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Theory]
    [InlineData("plain")]
    [InlineData("suffix")]
    [InlineData("depth")]
    [InlineData("conditions")]
    [InlineData("operations")]
    public void ProvisioningForFeed_PatchAboveTheFeedBudget_ThrowsArgumentException(
        string dimension
    )
    {
        // Arrange
        var data = Data(dimension);
        var denied = Denied(dimension);

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.ProvisioningForFeed("PATCH", null, data, null, denied));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("suffix")]
    [InlineData("depth")]
    [InlineData("conditions")]
    [InlineData("operations")]
    public void Sign_PatchAboveTheFeedBudget_ThrowsArgumentException(
        string dimension
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.ProvisioningForFeed("PATCH", null, Data(dimension), null, Allowed(dimension));
        var denied = Denied(dimension);

        // Act
        var error = Record.Exception(() => Sign(events, signing, denied));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("suffix")]
    [InlineData("depth")]
    [InlineData("conditions")]
    [InlineData("operations")]
    public async Task VerifyAsync_PatchWithinTheFeedBudget_ReturnsTheSignedEvents(
        string dimension
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var allowed = Allowed(dimension);
        var events = ScimSecurityEvents.ProvisioningForFeed("PATCH", null, Data(dimension), null, allowed);
        var token = Sign(events, signing, allowed);

        // Act
        var verified = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key, eventPolicy: allowed);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                events,
                JsonNode.Parse(
                    verified
                        .GetProperty("events")
                        .GetRawText())));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("suffix")]
    [InlineData("depth")]
    [InlineData("conditions")]
    [InlineData("operations")]
    public async Task VerifyAsync_PatchAboveTheFeedBudget_ThrowsScimProtocolException(
        string dimension
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var allowed = Allowed(dimension);
        var events = ScimSecurityEvents.ProvisioningForFeed("PATCH", null, Data(dimension), null, allowed);
        var token = Sign(events, signing, allowed);
        var denied = Denied(dimension);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: denied));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static string Path(
        string dimension
    ) => dimension switch
    {
        "plain" => new string('x', 65537),
        "suffix" => "items[label eq \"\u00e9\"].next",
        "depth" => "items[" + new string('(', 32) + "value pr" + new string(')', 32) + "]",
        "conditions" => "items[" + string.Join(" or ", Enumerable.Repeat("value pr", 101)) + "]",
        _ => "name",
    };

    private static int Count(
        string dimension
    ) => dimension == "operations"
        ? 101
        : 1;

    private static ScimSetEventPolicy Allowed(
        string dimension
    ) => new()
    {
        MaximumPatchOperations = Count(dimension),
        PatchPathLimits = new ScimFilterLimits(33, 101, Encoding.UTF8.GetByteCount(Path(dimension))),
    };

    private static ScimSetEventPolicy Denied(
        string dimension
    ) => dimension == "suffix"
        ? new ScimSetEventPolicy
        {
            PatchPathLimits =
                new ScimFilterLimits(maximumUtf8Bytes: Encoding.UTF8.GetByteCount(Path(dimension)) - 1),
        }
        : new ScimSetEventPolicy();

    private static JsonObject Data(
        string dimension
    )
    {
        var path = Path(dimension);

        return Assert
            .IsType<JsonNode>(
                JsonSerializer.SerializeToNode(
                    new
                    {
                        schemas = new[] { ScimMessageUris.PatchOp },
                        Operations = Enumerable.Repeat(
                            new
                            {
                                op = "remove",
                                path,
                            },
                            Count(dimension)),
                    }),
                exactMatch: false)
            .AsObject();
    }

    private static string Sign(
        JsonObject events,
        SigningCredentials signing,
        ScimSetEventPolicy policy
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        null,
        "/Custom/1",
        events,
        s_issuedAt,
        null,
        signing,
        policy);
}
