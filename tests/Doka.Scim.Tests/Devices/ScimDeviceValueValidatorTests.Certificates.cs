using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Doka.Scim.Tests.Devices;

public sealed partial class ScimDeviceValueValidatorTests
{
    [Theory]
    [InlineData("telemetry.example.com")]
    [InlineData("my-client42.EXAMPLE")]
    [InlineData("O=Example+OU=IT,C=US")]
    [InlineData("STREET=Harbor 1,L=Kiel,ST=Holstein")]
    [InlineData("CN=admin\\, new,DC=example")]
    [InlineData("1.2.3=#0C02C3A4")]
    [InlineData(@"UID=acct\C3\A4")]
    [InlineData(@"CN=\#literal\ ")]
    [InlineData("CN=#1C0400000061")]
    [InlineData("C=#13024445")]
    [InlineData("1.2.3=#30800201010000")]
    public void FindInvalidPath_CertificateSubjectAsWholeDnsNameOrDistinguishedName_ReturnsNull(
        string subject
    )
    {
        // Act
        var invalidPath = CheckEndpoint(SubjectPayload(subject));

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("CN= leading")]
    [InlineData("CN=name ")]
    [InlineData("CN=oops\\")]
    [InlineData("CN=oops\\A0")]
    [InlineData("CN=#0C02C3")]
    [InlineData("CN=#0C02FFFF")]
    [InlineData("CN=#020101")]
    [InlineData("CN=#1C0400110000")]
    [InlineData("C=#1303414243")]
    [InlineData("1.2.3=#308002010100")]
    [InlineData("1.2.3=#308002010100000500")]
    [InlineData("CN=valid,")]
    [InlineData("1.03.1=bad")]
    [InlineData("Unknown=abc")]
    [InlineData("bad_label.example")]
    [InlineData("192.0.2.1")]
    [InlineData("https://example.com")]
    [InlineData("")]
    public void FindInvalidPath_CertificateSubjectThatIsNoWholeName_ReturnsSubjectNamePath(
        string subject
    )
    {
        // Act
        var invalidPath = CheckEndpoint(SubjectPayload(subject));

        // Assert
        Assert.Equal(ScimDeviceSchemas.EndpointApp.Id + ":certificateInfo.subjectName", invalidPath);
    }

    [Fact]
    public void FindInvalidPath_CertificateInfoExplicitlyNull_ReturnsNull()
    {
        // Act
        var invalidPath = CheckEndpoint("{\"applicationType\":\"telemetry\",\"certificateInfo\":null}");

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"subjectName\":null}")]
    public void FindInvalidPath_CertificateInfoWithoutSubjectName_ReturnsNull(
        string info
    )
    {
        // Act
        var invalidPath = CheckEndpoint("{\"applicationType\":\"telemetry\",\"certificateInfo\":" + info + "}");

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"subjectName\":\"app.example\"}]")]
    [InlineData("{\"subjectName\":7}")]
    [InlineData("{\"subjectName\":\"app.example\",\"rootCA\":\"AQID\"}")]
    public void FindInvalidPath_CertificateInfoThatIsNoValidObject_ReturnsAPath(
        string info
    )
    {
        // Act
        var invalidPath = CheckEndpoint("{\"applicationType\":\"telemetry\",\"certificateInfo\":" + info + "}");

        // Assert
        Assert.NotNull(invalidPath);
    }

    [Fact]
    public void FindInvalidPath_RootCaWithOneCertificate_ReturnsNull()
    {
        // Arrange
        var certificate = CreateCertificate();

        // Act
        var invalidPath = CheckEndpoint(RootCaPayload(certificate));

        // Assert
        Assert.Null(invalidPath);
    }

    [Fact]
    public void FindInvalidPath_RootCaWithTwoCertificates_ReturnsAPath()
    {
        // Arrange
        var certificate = CreateCertificate();

        // Act
        var invalidPath = CheckEndpoint(RootCaPayload([.. certificate, .. certificate]));

        // Assert
        Assert.NotNull(invalidPath);
    }

    private static string SubjectPayload(
        string subject
    ) => JsonSerializer.Serialize(
        new
        {
            applicationType = "deviceControl",
            certificateInfo = new { subjectName = subject },
        });

    private static byte[] CreateCertificate()
    {
        using var key = ECDsa.Create();
        var request = new CertificateRequest("CN=Test", key, HashAlgorithmName.SHA256);
        using var certificate = request.Create(
            request.SubjectName,
            X509SignatureGenerator.CreateForECDsa(key),
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddDays(1),
            [1]);

        return certificate.RawData;
    }

    private static string RootCaPayload(
        byte[] raw
    ) => JsonSerializer.Serialize(
        new
        {
            applicationType = "TELEMETRY",
            certificateInfo = new
            {
                subjectName = "client.example",
                rootCA = Convert.ToBase64String(raw),
            },
        });

    private static string? CheckEndpoint(
        string json
    )
    {
        using var document = JsonDocument.Parse(json);
        return ScimDeviceValueValidator.FindInvalidPath(ScimDeviceSchemas.EndpointApp, document.RootElement);
    }
}
