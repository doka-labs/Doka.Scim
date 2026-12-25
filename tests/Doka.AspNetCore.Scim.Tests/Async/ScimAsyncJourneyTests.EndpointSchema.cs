using System.Security.Cryptography.X509Certificates;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string InvalidTrustAnchorPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
        "path":"certificateInfo.rootCA","value":"bm90IGEgY2VydA=="}]}
        """;

    private static readonly DateTimeOffset s_anchorNotBefore = new(
        2000,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero);

    private static readonly DateTimeOffset s_anchorNotAfter = new(
        2099,
        12,
        31,
        0,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public async Task GetEndpointAppSchema_ApplicationType_PublishesTheTwoRoleNames()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var fields = await ReadEndpointAppFieldsAsync(cancellationToken);

        // Assert
        var canonical = fields["applicationType"]
            .GetProperty("canonicalValues")
            .EnumerateArray()
            .Select(value => value.GetString())
            .ToArray();

        Assert.Equal(2, canonical.Length);
        Assert.Contains("deviceControl", canonical);
        Assert.Contains("telemetry", canonical);
    }

    [Theory]
    [InlineData("applicationType", true, false, "immutable")]
    [InlineData("applicationName", true, false, "readWrite")]
    [InlineData("clientToken", false, true, "readOnly")]
    [InlineData("certificateInfo.rootCA", false, true, "readWrite")]
    public async Task GetEndpointAppSchema_ContractField_PublishesItsStringCharacteristics(
        string path,
        bool required,
        bool exact,
        string mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var fields = await ReadEndpointAppFieldsAsync(cancellationToken);

        // Assert
        var field = FindSchemaField(fields, path);
        Assert.Equal(
            "string",
            field
                .GetProperty("type")
                .GetString());

        Assert.False(
            field
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            required,
            field
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            exact,
            field
                .GetProperty("caseExact")
                .GetBoolean());

        Assert.Equal(
            mutability,
            field
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            field
                .GetProperty("returned")
                .GetString());

        Assert.Equal(
            "none",
            field
                .GetProperty("uniqueness")
                .GetString());
    }

    [Fact]
    public async Task PostEndpointApp_WithATrustAnchor_AcknowledgesTheCertificateWithoutAClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var anchor = NewTrustAnchor();

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            CollectorEndpointApp(anchor),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        AssertAcknowledgedCertificate(await ReadAsync(created, cancellationToken), anchor);
    }

    [Fact]
    public async Task PostEndpointApp_CertificateInfoWithoutSubjectName_CreatesTheAppWithTheTrustAnchor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var anchor = NewTrustAnchor();

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            CollectorEndpointApp(anchor, null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var info = (await ReadAsync(created, cancellationToken)).GetProperty("certificateInfo");
        Assert.Equal(
            anchor,
            info
                .GetProperty("rootCA")
                .GetString());

        Assert.False(info.TryGetProperty("subjectName", out _));
    }

    [Fact]
    public async Task PostEndpointApp_CertificateInfoWithASubjectNameThatIsNoName_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            CollectorEndpointApp(NewTrustAnchor(), "CN=valid,"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_NullSubjectName_CreatesTheApp()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            EndpointAppWithSubject("null"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_AuthorityRequiresTheMissingSubjectName_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.RequireSubjectName = true;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            CollectorEndpointApp(NewTrustAnchor(), null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("true")]
    [InlineData("""["collector.example"]""")]
    [InlineData("""{"value":"collector.example"}""")]
    public async Task PostEndpointApp_SubjectNameOfAnotherType_Returns400InvalidValue(
        string subjectName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            EndpointAppWithSubject(subjectName),
            cancellationToken);

        // Assert
        await AssertInvalidValueAsync(refused, cancellationToken);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("true")]
    [InlineData("""["collector.example"]""")]
    [InlineData("""{"value":"collector.example"}""")]
    public async Task PutEndpointApp_SubjectNameOfAnotherType_Returns400InvalidValue(
        string subjectName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateCollectorEndpointAppAsync(NewTrustAnchor(), cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Put,
            target,
            EndpointAppWithSubject(subjectName),
            cancellationToken);

        // Assert
        await AssertInvalidValueAsync(refused, cancellationToken);
    }

    [Fact]
    public async Task PatchEndpointApp_InvalidTrustAnchor_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateCollectorEndpointAppAsync(NewTrustAnchor(), cancellationToken);

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, target, InvalidTrustAnchorPatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task PatchEndpointApp_InvalidTrustAnchor_PreservesTheRevisionAndTheCertificate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var anchor = NewTrustAnchor();
        var target = await CreateCollectorEndpointAppAsync(anchor, cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, target, InvalidTrustAnchorPatch, cancellationToken);

        // Assert
        using var get = await SendAsync(HttpMethod.Get, target, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(before.Headers.ETag, get.Headers.ETag);
        AssertAcknowledgedCertificate(await ReadAsync(get, cancellationToken), anchor);
    }

    [Fact]
    public async Task PatchEndpointApp_ValidTrustAnchor_ReplacesItUnderANewRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateCollectorEndpointAppAsync(NewTrustAnchor(), cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, cancellationToken);
        var next = NewTrustAnchor();
        var replacement = JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "certificateInfo.rootCA",
                        value = next,
                    },
                },
            });

        // Act
        using var rotated = await SendAsync(HttpMethod.Patch, target, replacement, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        using var reloaded = await SendAsync(HttpMethod.Get, target, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, reloaded.StatusCode);
        Assert.NotEqual(before.Headers.ETag, reloaded.Headers.ETag);
        var saved = await ReadAsync(reloaded, cancellationToken);
        Assert.Equal(
            next,
            saved
                .GetProperty("certificateInfo")
                .GetProperty("rootCA")
                .GetString());

        Assert.False(saved.TryGetProperty("clientToken", out _));
    }

    private static async Task AssertInvalidValueAsync(
        HttpResponseMessage refused,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(
            "invalidValue",
            (await ReadAsync(refused, cancellationToken))
            .GetProperty("scimType")
            .GetString());
    }

    private static string EndpointAppWithSubject(
        string subjectName
    ) => $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:EndpointApp"],"applicationName":"Collector",
         "applicationType":"telemetry","certificateInfo":{"subjectName":{{{subjectName}}} } }
        """;

    private static void AssertAcknowledgedCertificate(
        JsonElement resource,
        string anchor
    )
    {
        Assert.Equal(
            anchor,
            resource
                .GetProperty("certificateInfo")
                .GetProperty("rootCA")
                .GetString());

        Assert.Equal(
            "collector.example",
            resource
                .GetProperty("certificateInfo")
                .GetProperty("subjectName")
                .GetString());

        Assert.False(resource.TryGetProperty("clientToken", out _));
    }

    private static JsonElement FindSchemaField(
        Dictionary<string, JsonElement> fields,
        string path
    )
    {
        var parts = path.Split('.');

        return parts.Length == 1
            ? fields[path]
            : fields[parts[0]]
                .GetProperty("subAttributes")
                .EnumerateArray()
                .Single(field => field
                    .GetProperty("name")
                    .ValueEquals(parts[1]));
    }

    /// <summary>Creates a root that the enrollment authority allows.</summary>
    private string NewTrustAnchor()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var certificate = new CertificateRequest("CN=Fixture Root", key, HashAlgorithmName.SHA256);
        certificate.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var root = certificate.CreateSelfSigned(s_anchorNotBefore, s_anchorNotAfter);
        _authority.AuthorizedAnchors.Enqueue(root.GetCertHashString(HashAlgorithmName.SHA256));

        return Convert.ToBase64String(root.RawData);
    }

    private static string CollectorEndpointApp(
        string anchor,
        string? subjectName = "collector.example"
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
            applicationName = "Collector",
            applicationType = "telemetry",
            certificateInfo = subjectName is null
                ? (object)new { rootCA = anchor }
                : new
                {
                    subjectName,
                    rootCA = anchor,
                },
        });

    private async Task<Dictionary<string, JsonElement>> ReadEndpointAppFieldsAsync(
        CancellationToken cancellationToken
    )
    {
        using var schema = await SendAsync(
            HttpMethod.Get,
            "Schemas/urn:ietf:params:scim:schemas:core:2.0:EndpointApp",
            cancellationToken);

        schema.EnsureSuccessStatusCode();

        return (await ReadAsync(schema, cancellationToken))
            .GetProperty("attributes")
            .EnumerateArray()
            .ToDictionary(field => Assert.IsType<string>(
                field
                    .GetProperty("name")
                    .GetString(),
                exactMatch: false));
    }

    private async Task<string> CreateCollectorEndpointAppAsync(
        string anchor,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            CollectorEndpointApp(anchor),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return "EndpointApps/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();
    }
}
