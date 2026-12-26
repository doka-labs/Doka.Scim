using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string BulkEnrollment = "bulk";
    private const string AsyncEnrollment = "async";

    [Fact]
    public async Task PostEndpointApp_ClientTokenExcluded_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            "EndpointApps?excludedAttributes=clientToken",
            ControlsEndpointApp(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_DirectRequest_IssuesA32ByteClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        using var issued = await SendAsync(HttpMethod.Post, "EndpointApps", ControlsEndpointApp(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        var issuedToken = Assert.IsType<string>(
            (await ReadAsync(issued, cancellationToken))
            .GetProperty("clientToken")
            .GetString(),
            exactMatch: false);

        Assert.Equal(
            32,
            Convert.FromBase64String(issuedToken)
                .Length);
    }

    [Fact]
    public async Task PostBulk_EndpointAppWithAgreedRetrieval_Returns201WithoutTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        _authority.AgreedRetrieval = true;

        // Act
        using var batch = await SendAsync(HttpMethod.Post, "Bulk", EndpointAppBulk(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        var part = Assert.Single(BulkParts(await ReadAsync(batch, cancellationToken)));
        Assert.Equal("201", PartStatus(part));

        Assert.False(
            part
                .GetProperty("response")
                .TryGetProperty("clientToken", out _));
    }

    [Fact]
    public async Task PostBulk_EndpointAppWithoutAgreedRetrieval_Returns403WithoutTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        _authority.AgreedRetrieval = false;

        // Act
        using var batch = await SendAsync(HttpMethod.Post, "Bulk", EndpointAppBulk(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        var part = Assert.Single(BulkParts(await ReadAsync(batch, cancellationToken)));
        Assert.Equal("403", PartStatus(part));

        Assert.False(
            part
                .GetProperty("response")
                .TryGetProperty("clientToken", out _));
    }

    [Fact]
    public async Task GetAsyncResult_EndpointAppWithAgreedRetrieval_CompletesWithoutTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        _authority.AgreedRetrieval = true;
        using var pending = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(ControlsEndpointApp()) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        var txn = pending
            .Headers
            .GetValues("Set-Txn")
            .Single();

        // Act
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "201",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());

        Assert.DoesNotContain("clientToken", claims.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsyncResult_EndpointAppWithoutAgreedRetrieval_CompletesWith403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;
        _authority.AgreedRetrieval = false;
        using var pending = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(ControlsEndpointApp()) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        var txn = pending
            .Headers
            .GetValues("Set-Txn")
            .Single();

        // Act
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "403",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());

        Assert.DoesNotContain("clientToken", claims.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(BulkEnrollment)]
    [InlineData(AsyncEnrollment)]
    public async Task GetEndpointApp_EnrolledWithAgreedRetrieval_ReturnsTheClientTokenUnderANewerVersion(
        string enrollment
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var enrolled = await EnrollEndpointAppAsync(enrollment, cancellationToken);

        // Act
        using var get = await SendAsync(HttpMethod.Get, EndpointAppRoute(enrolled), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var direct = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            32,
            Convert.FromBase64String(
                    Assert.IsType<string>(
                        direct
                            .GetProperty("clientToken")
                            .GetString(),
                        exactMatch: false))
                .Length);

        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(get.Headers.ETag, exactMatch: false)
                .ToString(),
            direct
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.NotEqual(
            get.Headers.ETag.ToString(),
            enrolled
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData(BulkEnrollment)]
    [InlineData(AsyncEnrollment)]
    public async Task DeleteEndpointApp_EnrolledWithAgreedRetrieval_RemovesTheApp(
        string enrollment
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = EndpointAppRoute(await EnrollEndpointAppAsync(enrollment, cancellationToken));

        // Act
        using var remove = await SendAsync(HttpMethod.Delete, route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        using var deleted = await SendAsync(HttpMethod.Get, route, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_CertificateSubjectExcluded_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        using var hiddenCertificate = await SendAsync(
            HttpMethod.Post,
            "EndpointApps?excludedAttributes=certificateInfo.subjectName",
            CertificateEndpointApp(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, hiddenCertificate.StatusCode);
    }

    [Fact]
    public async Task PostEndpointApp_WithACertificate_ReturnsTheBindingWithoutAClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        using var acceptedCertificate = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            CertificateEndpointApp(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, acceptedCertificate.StatusCode);
        var binding = await ReadAsync(acceptedCertificate, cancellationToken);
        Assert.Equal(
            "host.example",
            binding
                .GetProperty("certificateInfo")
                .GetProperty("subjectName")
                .GetString());

        Assert.False(binding.TryGetProperty("clientToken", out _));
    }

    private static string ControlsEndpointApp() => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
            applicationName = "controls",
            applicationType = "deviceControl",
        });

    private static string CertificateEndpointApp() => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
            applicationName = "certificate",
            applicationType = "telemetry",
            certificateInfo = new { subjectName = "host.example" },
        });

    private static string EndpointAppBulk(
        string? app = null
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_bulkSchema,
            Operations = new[]
            {
                new
                {
                    method = "POST",
                    path = "/EndpointApps",
                    bulkId = "registration",
                    data = JsonSerializer.Deserialize<JsonElement>(app ?? ControlsEndpointApp()),
                },
            },
        });

    private static string EndpointAppRoute(
        JsonElement enrolled
    ) => "EndpointApps/"
        + enrolled
            .GetProperty("id")
            .GetString();

    /// <summary>
    /// Enrolls an endpoint app with agreed retrieval and returns the enrollment response it reported.
    /// </summary>
    private async Task<JsonElement> EnrollEndpointAppAsync(
        string enrollment,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        _authority.AgreedRetrieval = true;
        if (enrollment == BulkEnrollment)
        {
            using var batch = await SendAsync(HttpMethod.Post, "Bulk", EndpointAppBulk(), cancellationToken);
            var part = BulkParts(await ReadAsync(batch, cancellationToken))
                .Single();

            RequireOutcome("201", PartStatus(part));

            return part.GetProperty("response");
        }

        using var pending = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(ControlsEndpointApp()) { Async = true },
            cancellationToken);

        var txn = pending
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var claims = ScimSetCodec.Verify(
            await ResultAsync("AsyncResults/" + txn, cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        var completion = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        RequireOutcome(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        return completion.GetProperty("response");
    }
}
