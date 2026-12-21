using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimBinaryValueTests
{
    private const string NotACertificate = "/w==";

    private static readonly ScimResourceTypeDefinition s_rebuiltUser = RebuiltUser();

    [Fact]
    public void Parse_RebuiltUserSchemaWithANonCertificateValue_ThrowsInvalidValue()
    {
        // Arrange
        var body = Body(NotACertificate);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, s_rebuiltUser));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Fact]
    public void Parse_AccessCheckDenyingTheCertificatePath_ThrowsForbiddenBeforeDecoding()
    {
        // Arrange
        var body = Body(NotACertificate);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(
            body,
            s_rebuiltUser,
            64,
            (_, field) =>
            {
                if (field == "x509Certificates.value")
                {
                    throw new ScimProtocolException(403, null, "Denied.");
                }
            },
            canonicalValues: true));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, denied.Status);
    }

    [Fact]
    public void Parse_RebuiltUserSchemaWithACertificate_ValidatesOnlyTheCertificatePath()
    {
        // Arrange
        var valid = Convert.ToBase64String(CertificateOctets());
        var body = Body(valid);

        // Act
        var stored = ScimResourceInputValidator.Parse(body, s_rebuiltUser)
            .WritableAttributes;

        // Assert
        Assert.Equal(
            valid,
            stored
                .GetProperty("x509Certificates")[0]
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            NotACertificate,
            stored
                .GetProperty("attachments")[0]
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public void Apply_ProjectionSelectingAStoredCertificate_ReturnsTheCertificateText()
    {
        // Arrange
        var valid = Convert.ToBase64String(CertificateOctets());
        var stored = ScimResourceInputValidator.Parse(Body(valid), s_rebuiltUser)
            .WritableAttributes;

        var selected = new ScimResourceProjection(s_rebuiltUser, _ => true, (_, _) => true);

        // Act
        var view = selected.Apply(stored);

        // Assert
        Assert.Equal(
            valid,
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(view["x509Certificates"], exactMatch: false)[0],
                    exactMatch: false)["value"]);
    }

    [Fact]
    public void Apply_ProjectionSelectingAStoredNonCertificateValue_ThrowsServiceUnavailable()
    {
        // Arrange
        var invalid = Stored(NotACertificate);
        var selected = new ScimResourceProjection(s_rebuiltUser, _ => true, (_, _) => true);

        // Act
        var error = Record.Exception(() => selected.Apply(invalid));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public void Apply_ProjectionSelectingTwoConcatenatedCertificates_ThrowsServiceUnavailable()
    {
        // Arrange
        var invalid = Stored(TwoConcatenatedCertificates());
        var selected = new ScimResourceProjection(s_rebuiltUser, _ => true, (_, _) => true);

        // Act
        var error = Record.Exception(() => selected.Apply(invalid));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public void Apply_ProjectionWithoutAccessToAStoredNonCertificateValue_OmitsItWithoutDecoding()
    {
        // Arrange
        var invalid = Stored(NotACertificate);
        var restricted = RestrictedProjection();

        // Act
        var view = restricted.Apply(invalid);

        // Assert
        Assert.False(view.ContainsKey("x509Certificates"));
        Assert.Equal(
            NotACertificate,
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(view["attachments"], exactMatch: false)[0],
                    exactMatch: false)["value"]);
    }

    [Fact]
    public void Apply_ProjectionWithoutAccessToTwoConcatenatedCertificates_OmitsThemWithoutDecoding()
    {
        // Arrange
        var invalid = Stored(TwoConcatenatedCertificates());
        var restricted = RestrictedProjection();

        // Act
        var view = restricted.Apply(invalid);

        // Assert
        Assert.False(view.ContainsKey("x509Certificates"));
        Assert.Equal(
            NotACertificate,
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(view["attachments"], exactMatch: false)[0],
                    exactMatch: false)["value"]);
    }

    private static ScimResourceTypeDefinition RebuiltUser()
    {
        var binary = new ScimAttributeDefinition("value", ScimAttributeType.Binary, caseExact: true);
        var schema = new ScimSchemaDefinition(
            ScimIdentitySchemas.User.Id,
            "User",
            [
                new ScimAttributeDefinition(
                    "x509Certificates",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes: [binary]),
                new ScimAttributeDefinition(
                    "attachments",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes: [binary]),
            ]);

        return new ScimResourceTypeDefinition("User", "/Users", schema);
    }

    private static byte[] Body(
        string certificate
    ) => JsonSerializer.SerializeToUtf8Bytes(
        new
        {
            schemas = new[] { s_rebuiltUser.BaseSchema.Id },
            x509Certificates = new[] { new { value = certificate } },
            attachments = new[] { new { value = NotACertificate } },
        });

    private static JsonElement Stored(
        string certificate
    )
    {
        using var document = JsonDocument.Parse(Body(certificate));
        return document.RootElement.Clone();
    }

    private static byte[] CertificateOctets()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Fixture", key, HashAlgorithmName.SHA256);
        using var issued = request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));

        return issued.RawData;
    }

    private static string TwoConcatenatedCertificates()
    {
        var octets = CertificateOctets();
        byte[] pair = [.. octets, .. octets];

        return Convert.ToBase64String(pair);
    }

    private static ScimResourceProjection RestrictedProjection() => new(
        s_rebuiltUser,
        _ => true,
        (_, path) => path != "x509Certificates.value");
}
