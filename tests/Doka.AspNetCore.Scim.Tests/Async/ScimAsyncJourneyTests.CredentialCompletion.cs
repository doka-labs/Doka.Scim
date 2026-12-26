using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Doka.Scim.Protocol.Async;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string Enrollment = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:EndpointApp"],"applicationName":"receiver",
        "applicationType":"deviceControl"}
        """;

    public static TheoryData<bool, bool, bool, bool, bool> UnqualifiedCredentialChannels { get; } = new()
    {
        { true, true, false, false, true },
        { false, true, true, false, true },
        { true, false, true, false, true },
        { true, true, false, true, true },
        { true, true, true, false, false },
        { true, true, true, true, false },
    };

    // WHY: The same channels as above with the completion status: only an agreed separate retrieval completes.
    public static TheoryData<bool, bool, bool, bool, bool, string> UnqualifiedCredentialOutcomes { get; } = new()
    {
        { true, true, false, false, true, "403" },
        { false, true, true, false, true, "403" },
        { true, false, true, false, true, "403" },
        { true, true, false, true, true, "201" },
        { true, true, true, false, false, "403" },
        { true, true, true, true, false, "201" },
    };

    [Fact]
    public async Task GetAsyncResult_CertificateEnrollmentWithAReleasableSubjectName_Completes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = await AcceptCertificateEnrollmentAsync(true, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(route, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_CertificateEnrollmentWithAHiddenSubjectName_CompletesWith403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = await AcceptCertificateEnrollmentAsync(false, cancellationToken);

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
    [InlineData(true, "collector.example")]
    [InlineData(false, null)]
    public async Task GetAsyncResult_CertificateEnrollment_ReleasesTheSubjectNameOnlyWhenAuthorized(
        bool visible,
        string? subjectName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = await AcceptCertificateEnrollmentAsync(visible, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(route, cancellationToken);

        // Assert
        var response = completion.GetProperty("response");
        Assert.Equal(
            subjectName,
            response.TryGetProperty("certificateInfo", out var certificate)
                ? certificate
                    .GetProperty("subjectName")
                    .GetString()
                : null);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task GetEndpointApps_AfterTheCertificateEnrollment_ListsTheAppOnlyWhenItCompleted(
        bool visible,
        int listed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var route = await AcceptCertificateEnrollmentAsync(visible, cancellationToken);
        await ResultAsync(route, cancellationToken);

        // Act
        using var inventory = await SendAsync(HttpMethod.Get, "EndpointApps", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, inventory.StatusCode);
        Assert.Equal(
            listed,
            (await ReadAsync(inventory, cancellationToken))
            .GetProperty("Resources")
            .GetArrayLength());
    }

    [Fact]
    public async Task GetAsyncResult_SignedOnlyCredentialCompletionOverAQualifiedTransport_ReleasesA32ByteClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartSignedOnlyCredentialHostAsync(cancellationToken);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(route, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            32,
            Convert.FromBase64String(
                    Assert.IsType<string>(
                        completion
                            .GetProperty("response")
                            .GetProperty("clientToken")
                            .GetString(),
                        exactMatch: false))
                .Length);
    }

    [Fact]
    public async Task GetAsyncResult_CredentialCompletionWithoutADisclosurePolicy_ReleasesTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartSignedOnlyCredentialHostAsync(cancellationToken, disclosurePolicy: false);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(route, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.True(
            completion
                .GetProperty("response")
                .TryGetProperty("clientToken", out _));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task ReadAsyncResult_SignedOnlyCredentialWithoutTransportProof_Returns403WithoutValidatorOrSecret(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartSignedOnlyCredentialHostAsync(cancellationToken);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);
        var secret = Assert.IsType<string>(
            (await ReadSignedCompletionAsync(route, cancellationToken))
            .GetProperty("response")
            .GetProperty("clientToken")
            .GetString(),
            exactMatch: false);

        using var validated = await SendAsync(HttpMethod.Head, route, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, validated.StatusCode);
        var tag = Assert
            .IsType<EntityTagHeaderValue>(validated.Headers.ETag, exactMatch: false)
            .ToString();

        _transportConfirmed = false;
        await RestartAsync(cancellationToken);

        // Act
        using var refused = await SendAsync(
            new HttpMethod(method),
            route,
            new AsyncSend { NoneMatch = tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Null(refused.Headers.ETag);
        Assert.DoesNotContain(
            secret,
            await refused.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(UnqualifiedCredentialOutcomes))]
    public async Task GetAsyncResult_UnqualifiedChannelOrRecipient_CompletesOnlyWithAgreedSeparateRetrieval(
        bool encrypted,
        bool feedRevision,
        bool recipientAllows,
        bool separateRetrieval,
        bool enrollmentVisible,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        var encryption = ArrangeUnqualifiedCredentialChannel(
            key,
            new CredentialChannel(encrypted, feedRevision, recipientAllows, separateRetrieval, enrollmentVisible));

        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        var outcome = await ReadCompletionAsync(encryption, route, cancellationToken);

        // Assert
        Assert.Equal(
            status,
            outcome
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(UnqualifiedCredentialChannels))]
    public async Task GetAsyncResult_UnqualifiedChannelOrRecipient_WithholdsTheClientToken(
        bool encrypted,
        bool feedRevision,
        bool recipientAllows,
        bool separateRetrieval,
        bool enrollmentVisible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        var encryption = ArrangeUnqualifiedCredentialChannel(
            key,
            new CredentialChannel(encrypted, feedRevision, recipientAllows, separateRetrieval, enrollmentVisible));

        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        var outcome = await ReadCompletionAsync(encryption, route, cancellationToken);

        // Assert
        Assert.False(
            outcome
                .GetProperty("response")
                .TryGetProperty("clientToken", out _));
    }

    private ScimSetEncryption? ArrangeUnqualifiedCredentialChannel(
        RSA key,
        CredentialChannel channel
    )
    {
        var encryption = channel.Encrypted
            ? new ScimSetEncryption(new RsaSecurityKey(key))
            : null;

        _authority.CompletionEncryption = encryption;
        _authority.CompletionFeedRevision = channel.FeedRevision
            ? "feed-v1"
            : null;

        _authority.CompletionCredentials = new ScimCompletionCredentials(
            "policy-v1",
            _ => channel.RecipientAllows,
            QualifiedConfidentialTransport: true);

        _authority.AgreedRetrieval = channel.SeparateRetrieval;
        if (!channel.EnrollmentVisible)
        {
            _authority.CompletionFeedScope = scope => scope.WithEnrollmentResponse(path => path != "clientToken");
        }

        _authority.CanRun = true;

        return encryption;
    }

    private async Task<string> AcceptCertificateEnrollmentAsync(
        bool visible,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        _authority.CompletionFeedScope = scope
            => scope.WithEnrollmentResponse(path => visible || path != "certificateInfo.subjectName");

        var body = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
                applicationName = "collector",
                applicationType = "telemetry",
                certificateInfo = new { subjectName = "collector.example" },
            });

        using var accepted = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(body) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        return "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single();
    }

    private async Task<string> AcceptEndpointEnrollmentAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(Enrollment) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        return "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single();
    }

    private async Task<JsonElement> ReadSignedCompletionAsync(
        string route,
        CancellationToken cancellationToken
    ) => ScimSetCodec
        .Verify(await ResultAsync(route, cancellationToken), Authority.Issuer, Authority.Audience, _authority.Key)
        .GetProperty("events")
        .GetProperty(ScimEventUris.AsyncResponse);

    private async Task<JsonElement> ReadEncryptedCompletionAsync(
        ScimSetEncryption encryption,
        string route,
        CancellationToken cancellationToken
    ) => encryption
        .Verify(await ResultAsync(route, cancellationToken), Authority.Issuer, Authority.Audience, _authority.Key)
        .GetProperty("events")
        .GetProperty(ScimEventUris.AsyncResponse);

    private Task<JsonElement> ReadCompletionAsync(
        ScimSetEncryption? encryption,
        string route,
        CancellationToken cancellationToken
    ) => encryption is null
        ? ReadSignedCompletionAsync(route, cancellationToken)
        : ReadEncryptedCompletionAsync(encryption, route, cancellationToken);

    /// <summary>
    /// Restarts on a loopback TLS listener whose certificate the client pins, with completions that release the client
    /// token only over that qualified transport and without a completion feed.
    /// </summary>
    private async Task StartSignedOnlyCredentialHostAsync(
        CancellationToken cancellationToken,
        bool disclosurePolicy = true
    )
    {
        _authority.OmitCompletionFeed = true;
        _authority.CompletionCredentials = new ScimCompletionCredentials(
            "direct-recipient-v1",
            field => field.Caller.Identity?.Name == "original"
                && field.Grant.CompletionFeed is null
                && field.Attribute == "clientToken",
            QualifiedConfidentialTransport: true);

        _authority.CanRun = true;
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        // WHY: Kestrel signs every TLS handshake with this certificate, so it lives as long as the host.
        var certificate = request.CreateSelfSigned(s_anchorNotBefore, s_anchorNotAfter);
        _transportCertificate = certificate;
        var serverCertificate = certificate.RawData;
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.WebHost.UseKestrel(options => options.Listen(
                        IPAddress.Loopback,
                        0,
                        listen => listen.UseHttps(certificate)));

                    if (!disclosurePolicy)
                    {
                        builder.Services.RemoveAll<IScimDeviceCredentialDisclosure>();
                    }
                },
                ClientHandler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    ServerCertificateCustomValidationCallback = (_, peer, _, errors) => peer is not null
                        && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0
                        && peer.RawDataMemory.Span.SequenceEqual(serverCertificate),
                },
            },
            cancellationToken);
    }

    private sealed record CredentialChannel(
        bool Encrypted,
        bool FeedRevision,
        bool RecipientAllows,
        bool SeparateRetrieval,
        bool EnrollmentVisible
    );
}
