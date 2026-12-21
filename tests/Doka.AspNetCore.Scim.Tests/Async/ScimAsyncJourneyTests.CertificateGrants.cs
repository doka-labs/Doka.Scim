using System.Security.Cryptography.X509Certificates;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string MalformedCertificate = "/w==";

    public static TheoryData<string, bool> DeniedCertificateValues { get; } = new()
    {
        { "x509Certificates", true },
        { "x509Certificates", false },
        { "x509Certificates.value", true },
        { "x509Certificates.value", false },
    };

    [Theory]
    [MemberData(nameof(DeniedCertificateValues))]
    public async Task PostUser_DeniedCertificateField_Returns403WithoutATransaction(
        string denied,
        bool authorizedValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var value = CertificateValue(authorizedValue);
        _authority.DeniedWriteField = denied;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                CertificateUser("rejected", value, null)
                    .ToJsonString()) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(refused.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [MemberData(nameof(DeniedCertificateValues))]
    public async Task PostBulk_DeniedCertificateField_RejectsThePartWith403(
        string denied,
        bool authorizedValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = CertificateBulk(CertificateValue(authorizedValue), false);
        _authority.DeniedWriteField = denied;

        // Act
        using var result = await SendAsync(HttpMethod.Post, "Bulk", bulk, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal("403", PartStatus(BulkParts(await ReadAsync(result, cancellationToken))[0]));
    }

    [Theory]
    [MemberData(nameof(DeniedCertificateValues))]
    public async Task PostBulk_CycleWithADeniedCertificateField_Rejects403AndFailsThePeerWith409(
        string denied,
        bool authorizedValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = CertificateBulk(CertificateValue(authorizedValue), true);
        _authority.DeniedWriteField = denied;

        // Act
        using var result = await SendAsync(HttpMethod.Post, "Bulk", bulk, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(
            ["403", "409"],
            BulkParts(await ReadAsync(result, cancellationToken))
                .Select(PartStatus));
    }

    [Theory]
    [MemberData(nameof(DeniedCertificateValues))]
    public async Task GetBulkChild_DeferredBulkWithADeniedCertificateField_Completes403(
        string denied,
        bool authorizedValue
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.DeniedWriteField = denied;
        var route = await AcceptDeferredCertificateBulkAsync(CertificateValue(authorizedValue), cancellationToken);
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync(route, cancellationToken);

        // Assert
        Assert.Equal(
            "403",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData("x509Certificates")]
    [InlineData("x509Certificates.value")]
    public async Task GetAsyncResult_CertificateCreateQueuedBeforeTheDenial_Completes403(
        string denied
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueAuthorizedCertificateUserAsync(cancellationToken);
        _authority.DeniedWriteField = denied;
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync(queued, cancellationToken);

        // Assert
        Assert.Equal(
            "403",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData("x509Certificates")]
    [InlineData("x509Certificates.value")]
    public async Task ResultReads_EveryDeniedCertificateWrite_StoreNoUserAndNoJournal(
        string denied
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var routes = new List<string> { await QueueAuthorizedCertificateUserAsync(cancellationToken) };
        _authority.DeniedWriteField = denied;
        foreach (var value in new[] { AuthorizedCertificate(), MalformedCertificate })
        {
            using var refused = await SendAsync(
                HttpMethod.Post,
                "Users",
                new AsyncSend(
                    CertificateUser("rejected", value, null)
                        .ToJsonString()) { Async = true },
                cancellationToken);

            using var direct = await SendAsync(
                HttpMethod.Post,
                "Bulk",
                CertificateBulk(value, false),
                cancellationToken);

            using var cycle = await SendAsync(HttpMethod.Post, "Bulk", CertificateBulk(value, true), cancellationToken);
            routes.Add(await AcceptDeferredCertificateBulkAsync(value, cancellationToken));
        }

        _authority.CanRun = true;

        // Act
        foreach (var route in routes)
        {
            await ResultAsync(route, cancellationToken);
        }

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.False(
            await db
                .Set<ScimUser>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(cancellationToken));
    }

    private static string AuthorizedCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Fixture", key, HashAlgorithmName.SHA256);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));

        return Convert.ToBase64String(cert.RawData);
    }

    private static string CertificateValue(
        bool authorizedValue
    ) => authorizedValue
        ? AuthorizedCertificate()
        : MalformedCertificate;

    private static JsonObject CertificateUser(
        string name,
        string? value,
        string? peer
    )
    {
        var schemas = new JsonArray(ScimIdentitySchemas.User.Id);
        var user = new JsonObject
        {
            ["schemas"] = schemas,
            ["userName"] = name,
        };

        if (value is not null)
        {
            user["X509Certificates"] = new JsonArray(new JsonObject { ["Value"] = value });
        }

        if (peer is not null)
        {
            var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
            schemas.Add(enterprise);
            user[enterprise] = new JsonObject { ["manager"] = new JsonObject { ["value"] = "bulkId:" + peer } };
        }

        return user;
    }

    /// <summary>
    /// Builds a bulk whose first create carries the certificate and, in a cycle, names a second create as manager.
    /// </summary>
    private static string CertificateBulk(
        string value,
        bool cyclic
    )
    {
        var operations = new JsonArray
        {
            CertificateBulkCreate(
                "one",
                CertificateUser(
                    "first",
                    value,
                    cyclic
                        ? "two"
                        : null)),
        };

        if (cyclic)
        {
            operations.Add(CertificateBulkCreate("two", CertificateUser("second", null, "one")));
        }

        return new JsonObject
        {
            ["schemas"] = new JsonArray(s_bulkSchema[0]),
            ["Operations"] = operations,
        }.ToJsonString();
    }

    private static JsonObject CertificateBulkCreate(
        string id,
        JsonObject user
    ) => new()
    {
        ["method"] = "POST",
        ["path"] = "/Users",
        ["bulkId"] = id,
        ["data"] = user,
    };

    private async Task<string> QueueAuthorizedCertificateUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var queued = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                CertificateUser("deferred", AuthorizedCertificate(), null)
                    .ToJsonString()) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);

        return "AsyncResults/"
            + queued
                .Headers
                .GetValues("Set-Txn")
                .Single();
    }

    private async Task<string> AcceptDeferredCertificateBulkAsync(
        string value,
        CancellationToken cancellationToken
    )
    {
        using var pendingBulk = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(CertificateBulk(value, false)) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pendingBulk.StatusCode);

        return "AsyncResults/"
            + pendingBulk
                .Headers
                .GetValues("Set-Txn")
                .Single()
            + "/0";
    }
}
