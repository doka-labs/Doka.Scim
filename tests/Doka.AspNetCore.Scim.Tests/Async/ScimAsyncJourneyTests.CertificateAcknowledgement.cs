using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string SynchronousBulkChannel = "synchronous-bulk";
    private const string AsyncResourceChannel = "async-resource";
    private const string AsyncBulkChannel = "async-bulk";

    private const string OverLimitQualifiedDuplicateBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","bulkId":"one","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first","username":"last"}},
        {"method":"DELETE","path":"/Users/other"}]}
        """;

    [Theory]
    [InlineData(SynchronousBulkChannel, HttpStatusCode.OK)]
    [InlineData(AsyncResourceChannel, HttpStatusCode.Accepted)]
    [InlineData(AsyncBulkChannel, HttpStatusCode.Accepted)]
    public async Task PostEndpointApp_CertificateWithoutSuccessBodies_RejectsTheEnrollmentWith403(
        string channel,
        HttpStatusCode response
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithoutSuccessBodiesAsync(cancellationToken);

        // Act
        var enrollment = await EnrollCertificateAsync(channel, cancellationToken);

        // Assert
        Assert.Equal(response, enrollment.Response);
        Assert.Equal("403", enrollment.Status);
    }

    [Theory]
    [InlineData(SynchronousBulkChannel)]
    [InlineData(AsyncResourceChannel)]
    [InlineData(AsyncBulkChannel)]
    public async Task PostEndpointApp_CertificateWithoutSuccessBodies_StoresNothing(
        string channel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithoutSuccessBodiesAsync(cancellationToken);

        // Act
        await EnrollCertificateAsync(channel, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.False(
            await db
                .Set<ScimResourceRecord>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimDeviceCredentialRecord>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(cancellationToken));
    }

    [Fact]
    public async Task GetServiceProviderConfig_QualifiedDuplicateHost_PublishesTheBulkOperationLimit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOneBulkOperationAsync(cancellationToken);

        // Act
        using var configuration = await SendAsync(HttpMethod.Get, "ServiceProviderConfig", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configuration.StatusCode);
        Assert.Equal(
            1,
            (await ReadAsync(configuration, cancellationToken))
            .GetProperty("bulk")
            .GetProperty("maxOperations")
            .GetInt32());
    }

    [Fact]
    public async Task PostBulk_QualifiedDuplicateOverThePublishedLimit_Returns413NamingTheLimitBeforeAcceptance()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOneBulkOperationAsync(cancellationToken);
        using var configuration = await SendAsync(HttpMethod.Get, "ServiceProviderConfig", cancellationToken);
        var limit = (await ReadAsync(configuration, cancellationToken))
            .GetProperty("bulk")
            .GetProperty("maxOperations")
            .GetInt32();

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(OverLimitQualifiedDuplicateBulk) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "413",
            error
                .GetProperty("status")
                .GetString());

        Assert.Contains(
            $"{limit} operations",
            error
                .GetProperty("detail")
                .GetString());

        Assert.False(response.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostBulk_QualifiedDuplicateOverThePublishedLimit_StoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithOneBulkOperationAsync(cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(OverLimitQualifiedDuplicateBulk) { Async = true },
            cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        Assert.False(
            await db
                .Set<ScimUser>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(cancellationToken));
    }

    private static object CertificateEnrollment() => new
    {
        schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
        applicationName = "certificate",
        applicationType = "telemetry",
        certificateInfo = new { subjectName = "host.example" },
    };

    private static string CertificateEnrollmentBulk() => JsonSerializer.Serialize(
        new
        {
            schemas = s_bulkSchema,
            Operations = new[]
            {
                new
                {
                    method = "POST",
                    path = "/EndpointApps",
                    bulkId = "cert",
                    data = CertificateEnrollment(),
                },
            },
        });

    private async Task RestartWithoutSuccessBodiesAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(new AsyncHostOptions { IncludeSuccess = false }, cancellationToken);
        _authority.CanRun = true;
    }

    private async Task RestartWithOneBulkOperationAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.QualifyDuplicates = true;
        _authority.OriginalCapabilities = () => new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("test", "Test", "Test authentication.")],
            bulkMaxOperations: 1,
            bulkMaxPayloadSize: 16384,
            asyncRequest: "request");

        await StartAsync(cancellationToken);
    }

    /// <summary>
    /// Sends the certificate enrollment over the channel and returns the status the channel reports for it.
    /// </summary>
    private async Task<CertificateEnrollmentOutcome> EnrollCertificateAsync(
        string channel,
        CancellationToken cancellationToken
    )
    {
        if (channel == SynchronousBulkChannel)
        {
            using var syncBulk = await SendAsync(
                HttpMethod.Post,
                "Bulk",
                CertificateEnrollmentBulk(),
                cancellationToken);

            return new CertificateEnrollmentOutcome(
                syncBulk.StatusCode,
                PartStatus(BulkParts(await ReadAsync(syncBulk, cancellationToken))[0]));
        }

        var asBulk = channel == AsyncBulkChannel;
        using var accepted = await SendAsync(
            HttpMethod.Post,
            asBulk
                ? "Bulk"
                : "EndpointApps",
            new AsyncSend(
                asBulk
                    ? CertificateEnrollmentBulk()
                    : JsonSerializer.Serialize(CertificateEnrollment())) { Async = true },
            cancellationToken);

        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var token = await ResultAsync(
            "AsyncResults/"
            + txn
            + (asBulk
                ? "/0"
                : ""),
            cancellationToken);

        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);

        return new CertificateEnrollmentOutcome(
            accepted.StatusCode,
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    private sealed record CertificateEnrollmentOutcome(
        HttpStatusCode Response,
        string? Status
    );
}
