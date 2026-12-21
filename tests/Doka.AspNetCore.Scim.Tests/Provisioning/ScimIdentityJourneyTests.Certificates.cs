using System.Formats.Asn1;
using System.Security.Cryptography.X509Certificates;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string OneByteCertificate = "/w==";
    private const string CertificatePatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";

    private static readonly string[] s_certificateBulkSchema = ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"];

    private static readonly string[] s_invalidCertificates =
    [
        "single-byte",
        "two-certificates",
        "trailing-byte",
        "pkcs7",
        "pem",
        "base64-pem",
        "non-canonical-boolean",
        "non-minimal-version-length",
        "truncated-extension",
        "extra-extension-data",
    ];

    private static readonly string[] s_invalidCertificatePatches = ["filtered-value", "replace-list", "pathless-add"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> InvalidCertificates => new(s_invalidCertificates);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> InvalidCertificatePatches => new(s_invalidCertificatePatches);

    [Fact]
    public async Task PostUser_CertificateWithoutTheWriteGrant_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();

        // Act
        using var forbidden = await SendAsync(
            HttpMethod.Post,
            "Users",
            "restricted",
            CertificateUser("forbidden", material.Valid),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task PostUser_UnpaddedDerCertificate_StoresTheDerBytes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            CertificateUser("valid", material.Valid.TrimEnd('=')),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var baseline = await ReadAsync(created, cancellationToken);
        var stored = Assert.IsType<string>(
            baseline
                .RootElement
                .GetProperty("x509Certificates")[0]
                .GetProperty("value")
                .GetString(),
            exactMatch: false);

        Assert.Equal(
            material.Der,
            Convert.FromBase64String(stored.PadRight(stored.Length + (4 - stored.Length % 4) % 4, '=')));
    }

    [Theory]
    [InlineData("restricted", true, "POST")]
    [InlineData("restricted", true, "PUT")]
    [InlineData("restricted", false, "POST")]
    [InlineData("restricted", false, "PUT")]
    [InlineData("certificate-parent", true, "POST")]
    [InlineData("certificate-parent", true, "PUT")]
    [InlineData("certificate-parent", false, "POST")]
    [InlineData("certificate-parent", false, "PUT")]
    public async Task WriteUser_CertificateWithoutTheCertificateGrant_Returns403(
        string actor,
        bool validValue,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();
        var path = await CreateCertificateUserAsync(material, cancellationToken);
        var value = validValue
            ? material.Valid
            : OneByteCertificate;

        // Act
        using var denied = method == "POST"
            ? await SendAsync(HttpMethod.Post, "Users", actor, CertificateUser("forbidden", value), cancellationToken)
            : await SendAsync(HttpMethod.Put, path, actor, CertificateUser("changed", value), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Theory]
    [MemberData(nameof(InvalidCertificates))]
    public async Task PostUser_InvalidCertificateEncoding_Returns400InvalidValue(
        string kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            CertificateUser("bad", material.Invalid[kind]),
            cancellationToken);

        // Assert
        await AssertInvalidCertificateAsync(refused, cancellationToken);
    }

    [Fact]
    public async Task PutUser_InvalidCertificate_Returns400InvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();
        var path = await CreateCertificateUserAsync(material, cancellationToken);

        // Act
        using var refusedPut = await SendAsync(
            HttpMethod.Put,
            path,
            "source-a",
            CertificateUser("changed", OneByteCertificate),
            cancellationToken);

        // Assert
        await AssertInvalidCertificateAsync(refusedPut, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(InvalidCertificatePatches))]
    public async Task PatchUser_InvalidCertificateAssignment_Returns400InvalidValue(
        string assignment
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();
        var path = await CreateCertificateUserAsync(material, cancellationToken);

        // Act
        using var refusedPatch = await SendAsync(
            HttpMethod.Patch,
            path,
            "source-a",
            InvalidCertificatePatch(assignment),
            cancellationToken);

        // Assert
        await AssertInvalidCertificateAsync(refusedPatch, cancellationToken);
    }

    [Fact]
    public async Task PatchUser_ValidCertificateForTheFilteredValue_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();
        var path = await CreateCertificateUserAsync(material, cancellationToken);

        // Act
        using var permittedPatch = await SendAsync(
            HttpMethod.Patch,
            path,
            "source-a",
            ValidCertificatePatch(material),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, permittedPatch.StatusCode);
    }

    [Fact]
    public async Task PostBulk_UserWithAnInvalidCertificate_RejectsTheOperationWithInvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var bulkReply = await SendAsync(
            HttpMethod.Post,
            "/binary/Bulk",
            "binary",
            InvalidCertificateBulk(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulkReply.StatusCode);
        using var bulkBody = await ReadAsync(bulkReply, cancellationToken);
        var result = Assert.Single(
            bulkBody
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "400",
            result
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "invalidValue",
            result
                .GetProperty("response")
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: every refused certificate write, the unchanged valid patch and the refused bulk operation
    // together must leave the stored user exactly as it was after the authorized replacement.
    [Fact]
    public async Task WriteUser_RefusedCertificateWrites_KeepTheStoredUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var material = CreateCertificateMaterial();
        var path = await CreateCertificateUserAsync(material, cancellationToken);
        using var authorizedPut = await SendAsync(
            HttpMethod.Put,
            path,
            "source-a",
            CertificateUser("valid", material.Valid),
            cancellationToken);

        using var before = await ReadAsync(authorizedPut, cancellationToken);

        // Act
        using var refusedPut = await SendAsync(
            HttpMethod.Put,
            path,
            "source-a",
            CertificateUser("changed", OneByteCertificate),
            cancellationToken);

        foreach (var assignment in s_invalidCertificatePatches)
        {
            using var refusedPatch = await SendAsync(
                HttpMethod.Patch,
                path,
                "source-a",
                InvalidCertificatePatch(assignment),
                cancellationToken);
        }

        using var permittedPatch = await SendAsync(
            HttpMethod.Patch,
            path,
            "source-a",
            ValidCertificatePatch(material),
            cancellationToken);

        using var bulkReply = await SendAsync(
            HttpMethod.Post,
            "/binary/Bulk",
            "binary",
            InvalidCertificateBulk(),
            cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        using var final = await ReadAsync(read, cancellationToken);
        Assert.True(JsonElement.DeepEquals(before.RootElement, final.RootElement));
    }

    private static CertificateMaterial CreateCertificateMaterial()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Fixture", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509Extension("1.3.6.1.4.1.32473.1", [0x04, 0x04, 0xfe, 0xee, 0xab, 0xcd], false));

        using var issued = request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
        var der = issued.RawData;
        var nonCanonical = der.ToArray();
        var critical = nonCanonical
            .AsSpan()
            .IndexOf((ReadOnlySpan<byte>)[0x06, 0x03, 0x55, 0x1d, 0x13, 0x01, 0x01, 0xff]);

        RequireDifferent(-1, critical);
        nonCanonical[critical + 7] = 0x01;
        var extension = der
            .AsSpan()
            .IndexOf((ReadOnlySpan<byte>)[0x04, 0x04, 0xfe, 0xee, 0xab, 0xcd]);

        RequireDifferent(-1, extension);
        var truncatedExtension = der.ToArray();
        truncatedExtension[extension + 1] = 5;
        var extraExtensionData = der.ToArray();
        extraExtensionData[extension + 1] = 3;
        var pkcs7 = new X509Certificate2Collection(issued).Export(X509ContentType.Pkcs7);
        if (pkcs7 is null)
        {
            throw new InvalidOperationException("The arranged value pkcs7 is missing.");
        }

        var pem = issued.ExportCertificatePem();

        return new CertificateMaterial(
            der,
            Convert.ToBase64String(der),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["single-byte"] = OneByteCertificate,
                ["two-certificates"] = Convert.ToBase64String([.. der, .. der]),
                ["trailing-byte"] = Convert.ToBase64String([.. der, 0]),
                ["pkcs7"] = Convert.ToBase64String(pkcs7),
                ["pem"] = pem,
                ["base64-pem"] = Convert.ToBase64String(Encoding.ASCII.GetBytes(pem)),
                ["non-canonical-boolean"] = Convert.ToBase64String(nonCanonical),
                ["non-minimal-version-length"] = Convert.ToBase64String(WithNonMinimalVersionLength(der)),
                ["truncated-extension"] = Convert.ToBase64String(truncatedExtension),
                ["extra-extension-data"] = Convert.ToBase64String(extraExtensionData),
            });
    }

    private static byte[] WithNonMinimalVersionLength(
        byte[] source
    )
    {
        var certificate = new AsnReader(source, AsnEncodingRules.DER).ReadSequence();
        var tbs = certificate.ReadSequence();
        tbs.ReadEncodedValue();
        var result = new AsnWriter(AsnEncodingRules.DER);
        using (result.PushSequence())
        {
            using (result.PushSequence())
            {
                result.WriteEncodedValue([0xa0, 0x04, 0x02, 0x81, 0x01, 0x02]);
                while (tbs.HasData)
                {
                    result.WriteEncodedValue(
                        tbs.ReadEncodedValue()
                            .Span);
                }
            }

            while (certificate.HasData)
            {
                result.WriteEncodedValue(
                    certificate.ReadEncodedValue()
                        .Span);
            }
        }

        return result.Encode();
    }

    private static string CertificateUser(
        string name,
        string value
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.User.Id },
            userName = name,
            x509Certificates = new[]
            {
                new
                {
                    value,
                    type = "work",
                },
            },
        });

    private async Task<string> CreateCertificateUserAsync(
        CertificateMaterial material,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            "Users",
            CertificateUser("valid", material.Valid.TrimEnd('=')),
            "source-a",
            cancellationToken);

        return "Users/" + id;
    }

    private static string InvalidCertificatePatch(
        string assignment
    )
    {
        object operation = assignment switch
        {
            "filtered-value" => new
            {
                op = "replace",
                path = "x509Certificates[type eq \"work\"].value",
                value = OneByteCertificate,
            },
            "replace-list" => new
            {
                op = "replace",
                path = "x509Certificates",
                value = new[] { new { value = OneByteCertificate } },
            },
            _ => new
            {
                op = "add",
                value = new { x509Certificates = new[] { new { value = OneByteCertificate } } },
            },
        };

        return JsonSerializer.Serialize(
            new
            {
                schemas = new[] { CertificatePatchSchema },
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "displayName",
                        value = "uncommitted",
                    },
                    operation,
                },
            });
    }

    private static string ValidCertificatePatch(
        CertificateMaterial material
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { CertificatePatchSchema },
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path = "x509Certificates[type eq \"work\"].value",
                    value = material.Valid,
                },
            },
        });

    private static string InvalidCertificateBulk()
    {
        using var data = JsonDocument.Parse(CertificateUser("bulk-bad", OneByteCertificate));

        return JsonSerializer.Serialize(
            new
            {
                schemas = s_certificateBulkSchema,
                Operations = new[]
                {
                    new
                    {
                        method = "POST",
                        path = "/Users",
                        bulkId = "bad",
                        data = data.RootElement,
                    },
                },
            });
    }

    private static async Task AssertInvalidCertificateAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "invalidValue",
            body
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    private sealed record CertificateMaterial(
        byte[] Der,
        string Valid,
        Dictionary<string, string> Invalid
    );
}
