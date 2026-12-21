using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Filters;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimNoticePathTests
{
    private const string Name = "2faStatus";

    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public void Provisioning_ExtraLiteralNameWithoutAnAgreement_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Provisioning("PUT", [Name], null));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void ProvisioningForFeed_ExtraLiteralNameInAnotherCase_ThrowsArgumentException()
    {
        // Arrange
        var policy = Agreement();

        // Act
        var error = Record.Exception(()
            => ScimSecurityEvents.ProvisioningForFeed("PUT", ["2fastatus"], null, null, policy));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void ProvisioningForFeed_ExtraLiteralNameAboveTheByteBudget_ThrowsArgumentException()
    {
        // Arrange
        var narrow = NarrowAgreement();

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.ProvisioningForFeed("PUT", [Name], null, null, narrow));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void AdditionalNoticeNames_NameWithASelector_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(()
            => new ScimSetEventPolicy { AdditionalNoticeNames = ["members[value eq \"private\"]"] });

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Sign_ExtraLiteralNameWithoutAnAgreement_ThrowsArgumentException()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.ProvisioningForFeed("PUT", [Name], null, null, Agreement());

        // Act
        var error = Record.Exception(() => SignUnderAgreement(events, signing, null));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public async Task VerifyAsync_ExtraLiteralNameUnderItsAgreement_ReturnsTheName()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var policy = Agreement();
        var token = SignExtraName(key, policy);

        // Act
        var accepted = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key, eventPolicy: policy);

        // Assert
        Assert.True(
            accepted
                .GetProperty("events")
                .GetProperty("urn:ietf:params:scim:event:prov:put:notice")
                .GetProperty("attributes")[0]
                .ValueEquals(Name));
    }

    [Fact]
    public async Task VerifyAsync_ExtraLiteralNameWithoutAnAgreement_ThrowsScimProtocolException()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var token = SignExtraName(key, Agreement());

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Fact]
    public async Task VerifyAsync_ExtraLiteralNameAboveTheByteBudget_ThrowsScimProtocolException()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var token = SignExtraName(key, Agreement());
        var narrow = NarrowAgreement();

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: narrow));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static ScimSetEventPolicy Agreement() => new() { AdditionalNoticeNames = [Name] };

    private static ScimSetEventPolicy NarrowAgreement() => new()
    {
        AdditionalNoticeNames = [Name],
        PatchPathLimits = new ScimFilterLimits(maximumUtf8Bytes: Name.Length - 1),
    };

    private static string SignExtraName(
        ECDsaSecurityKey key,
        ScimSetEventPolicy policy
    ) => SignUnderAgreement(
        ScimSecurityEvents.ProvisioningForFeed("PUT", [Name], null, null, policy),
        new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256),
        policy);

    private static string SignUnderAgreement(
        JsonObject events,
        SigningCredentials signing,
        ScimSetEventPolicy? agreement
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        null,
        "/Custom/subject",
        events,
        s_issuedAt,
        null,
        signing,
        agreement);
}
