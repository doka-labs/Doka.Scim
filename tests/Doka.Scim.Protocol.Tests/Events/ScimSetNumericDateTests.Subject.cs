using System.Security.Cryptography;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimSetNumericDateTests
{
    [Fact]
    public async Task VerifyAsync_StructuredSubjectUnderItsAgreement_ReturnsTheRecipientBoundIdentifiers()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var policy = SubjectPolicy(Identifiers());
        var rich = SignFor("/Users/1", ScimSecurityEvents.Transition(ScimEventUris.FeedAdd), key, policy);

        // Act
        var accepted = await ScimSetCodec.VerifyAsync(rich, "issuer", "audience", key, eventPolicy: policy);

        // Assert
        Assert.Equal(
            "receiver-42",
            accepted
                .GetProperty("sub_id")
                .GetProperty("externalId")
                .GetString());

        Assert.Equal(
            "1",
            accepted
                .GetProperty("sub_id")
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "agreed",
            accepted
                .GetProperty("sub_id")
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task VerifyAsync_StructuredSubjectWithoutItsAgreement_ThrowsScimProtocolException()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var rich = SignFor(
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            key,
            SubjectPolicy(Identifiers()));

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(rich, "issuer", "audience", key));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public async Task VerifyAsync_SubjectOfAnotherRecipient_CarriesNoExternalId()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var token = SignFor(
            "/Users/2",
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            key,
            SubjectPolicy(Identifiers()));

        // Act
        var minimal = await ScimSetCodec.VerifyAsync(token, "issuer", "audience", key);

        // Assert
        Assert.False(
            minimal
                .GetProperty("sub_id")
                .TryGetProperty("externalId", out _));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("format")]
    [InlineData("uri")]
    public void Sign_SubjectIdentifierOutsideTheAgreementOrOverridingTheEnvelope_ThrowsArgumentException(
        string name
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var identifiers = Identifiers();
        identifiers[name] = "forbidden";
        var policy = SubjectPolicy(identifiers);
        var events = ScimSecurityEvents.Transition(ScimEventUris.FeedAdd);

        // Act
        var error = Record.Exception(() => SignFor("/Users/1", events, key, policy));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Sign_SubjectIdentifierThatIsNotAString_ThrowsArgumentException()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var identifiers = Identifiers();
        identifiers["externalId"] = 42;
        var policy = SubjectPolicy(identifiers);
        var events = ScimSecurityEvents.Transition(ScimEventUris.FeedAdd);

        // Act
        var error = Record.Exception(() => SignFor("/Users/1", events, key, policy));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Sign_SubjectInsideAnEventPayload_ThrowsArgumentException()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var policy = SubjectPolicy(Identifiers());
        var events = ScimSecurityEvents.Transition(ScimEventUris.FeedAdd);
        Assert
                .IsType<JsonNode>(events["urn:ietf:params:scim:event:feed:add"], exactMatch: false)["sub_id"] =
            new JsonObject();

        // Act
        var error = Record.Exception(() => SignFor("/Users/2", events, key, policy));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    private static JsonObject Identifiers() => new()
    {
        ["id"] = "1",
        ["externalId"] = "receiver-42",
        ["userName"] = "agreed",
    };

    private static ScimSetEventPolicy SubjectPolicy(
        JsonObject identifiers
    ) => new()
    {
        SelectOutboundIdentifiers = uri => uri == "/Users/1"
            ? identifiers
            : null,
        AllowsSubjectIdentifier = (name, value) => name == "userName" && value.ValueEquals("agreed"),
    };

    private static string SignFor(
        string uri,
        JsonObject events,
        ECDsaSecurityKey key,
        ScimSetEventPolicy policy
    ) => ScimSetCodec.Sign(
        "issuer",
        "audience",
        null,
        uri,
        events,
        s_now,
        null,
        new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256),
        policy);
}
