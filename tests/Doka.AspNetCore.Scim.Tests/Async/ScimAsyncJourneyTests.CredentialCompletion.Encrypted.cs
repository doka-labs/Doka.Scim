using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task PostEndpointApp_EncryptedCredentialCompletionWithAShortWait_Returns202WithoutABody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(Enrollment)
            {
                Async = true,
                Wait = 1,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Empty(await accepted.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Single(accepted.Headers.GetValues("Set-Txn"));
    }

    [Fact]
    public async Task GetAsyncResult_EncryptedCredentialCompletion_ReturnsAFivePartTokenWithoutThePlainSecret()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var route = await AcceptEncryptedEnrollmentAsync(cancellationToken);

        // Act
        var ciphertext = await ResultAsync(route, cancellationToken);

        // Assert
        Assert.Equal(
            5,
            ciphertext.Split('.')
                .Length);

        var secret = Assert.IsType<string>(
            (await DecryptCompletionAsync(enrollment, ciphertext))
            .GetProperty("response")
            .GetProperty("clientToken")
            .GetString(),
            exactMatch: false);

        Assert.DoesNotContain(secret, ciphertext, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsyncResult_EncryptedCredentialCompletion_DecryptsToA201WithA32ByteClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var route = await AcceptEncryptedEnrollmentAsync(cancellationToken);

        // Act
        var ciphertext = await ResultAsync(route, cancellationToken);

        // Assert
        var outcome = await DecryptCompletionAsync(enrollment, ciphertext);
        Assert.Equal(
            "201",
            outcome
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            32,
            Convert.FromBase64String(
                    Assert.IsType<string>(
                        outcome
                            .GetProperty("response")
                            .GetProperty("clientToken")
                            .GetString(),
                        exactMatch: false))
                .Length);
    }

    [Fact]
    public async Task GetAsyncResult_EncryptedCredentialCompletion_AsksThePolicyForTheLiveAndTheHistoricalRelease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var route = await AcceptEncryptedEnrollmentAsync(cancellationToken);

        // Act
        var ciphertext = await ResultAsync(route, cancellationToken);

        // Assert
        var id = (await DecryptCompletionAsync(enrollment, ciphertext))
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        var txn = route["AsyncResults/".Length..];
        Assert.Contains(
            enrollment.Seen,
            field => !field.Historical && field.SubjectId == id && field.TransactionId == txn);

        Assert.Contains(
            enrollment.Seen,
            field => field.Historical && field.SubjectId == id && field.TransactionId == txn);
    }

    [Fact]
    public async Task VerifyAsync_EncryptedCredentialCompletionWithAnotherRecipientKey_ThrowsScimProtocolException()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);
        using var wrong = RSA.Create(2048);
        var otherRecipient = new ScimSetEncryption(new RsaSecurityKey(wrong));

        // Act
        var failure = await Record.ExceptionAsync(() => otherRecipient.VerifyAsync(
            completion.Ciphertext,
            Authority.Issuer,
            Authority.Audience,
            _authority.Key));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
    }

    [Fact]
    public async Task GetAsyncResult_EncryptedCredentialCompletionForAnotherActor_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);

        // Act
        using var foreign = await SendAsync(
            HttpMethod.Get,
            completion.Route,
            new AsyncSend { Actor = "other" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task GetEndpointApp_EnrolledWithAnEncryptedCompletion_ReturnsTheSameClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);

        // Act
        using var direct = await SendAsync(HttpMethod.Get, "EndpointApps/" + completion.Id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        Assert.Equal(
            completion.Secret,
            (await ReadAsync(direct, cancellationToken))
            .GetProperty("clientToken")
            .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_EncryptedCredentialCompletionAfterARestart_ReturnsTheSameCiphertext()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);
        await RestartAsync(cancellationToken);

        // Act
        var again = await ResultAsync(completion.Route, cancellationToken);

        // Assert
        Assert.Equal(completion.Ciphertext, again);
    }

    [Fact]
    public async Task GetAsyncResult_EncryptedCredentialCompletionWithItsCurrentValidatorAfterARestart_Returns304()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);
        var tag = await RestartAndReadCompletionTagAsync(completion.Route, cancellationToken);

        // Act
        using var fresh = await SendAsync(
            HttpMethod.Get,
            completion.Route,
            new AsyncSend { NoneMatch = tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, fresh.StatusCode);
    }

    [Fact]
    public async Task GetAsyncResult_ClientTokenOutsideTheEnrollmentResponseScope_Returns404WithoutValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);
        var tag = await RestartAndReadCompletionTagAsync(completion.Route, cancellationToken);
        _authority.CompletionFeedScope = scope => scope.WithEnrollmentResponse(path => path != "clientToken");

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Get,
            completion.Route,
            new AsyncSend { NoneMatch = tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Null(hidden.Headers.ETag);
    }

    [Fact]
    public async Task HeadAsyncResult_EndpointTokenHiddenOnRead_Returns404WithoutValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);
        var tag = await RestartAndReadCompletionTagAsync(completion.Route, cancellationToken);
        _authority.HideEndpointTokenOnRead = true;

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Head,
            completion.Route,
            new AsyncSend { NoneMatch = tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Null(hidden.Headers.ETag);
    }

    [Fact]
    public async Task HeadAsyncResult_EndpointTokenVisibleAgainAfterAHiddenRead_Returns304()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);
        var tag = await RestartAndReadCompletionTagAsync(completion.Route, cancellationToken);
        _authority.HideEndpointTokenOnRead = true;
        using var hidden = await SendAsync(
            HttpMethod.Head,
            completion.Route,
            new AsyncSend { NoneMatch = tag },
            cancellationToken);

        RequireOutcome(HttpStatusCode.NotFound, hidden.StatusCode);
        _authority.HideEndpointTokenOnRead = false;

        // Act
        using var visible = await SendAsync(
            HttpMethod.Head,
            completion.Route,
            new AsyncSend { NoneMatch = tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, visible.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task ReadAsyncResult_HistoricalCredentialDisclosureWithdrawn_Returns404WithoutValidatorOrTransaction(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var enrollment = ArrangeEncryptedEnrollment();
        var completion = await CompleteEncryptedEnrollmentAsync(enrollment, cancellationToken);
        var tag = await RestartAndReadCompletionTagAsync(completion.Route, cancellationToken);
        enrollment.AllowHistory = false;

        // Act
        using var refused = await SendAsync(
            new HttpMethod(method),
            completion.Route,
            new AsyncSend { NoneMatch = tag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Null(refused.Headers.ETag);
        Assert.False(refused.Headers.Contains("Set-Txn"));
    }

    private async Task<JsonElement> DecryptCompletionAsync(
        EncryptedEnrollment enrollment,
        string ciphertext
    ) => (await enrollment.Encryption.VerifyAsync(ciphertext, Authority.Issuer, Authority.Audience, _authority.Key))
        .GetProperty("events")
        .GetProperty(ScimEventUris.AsyncResponse);

    /// <summary>
    /// Encrypts completions for a fresh recipient and releases the client token only to the original caller over the
    /// original feed, for the live read and, while allowed, for historical reads.
    /// </summary>
    private EncryptedEnrollment ArrangeEncryptedEnrollment()
    {
        var enrollment = new EncryptedEnrollment();
        var encryption = enrollment.Encryption;
        _authority.CompletionEncryption = encryption;
        _authority.CompletionFeedRevision = "feed-disclosure-v1";
        _authority.CompletionCredentials = new ScimCompletionCredentials(
            "policy-v1",
            field =>
            {
                enrollment.Seen.Enqueue(field);

                return field.Caller.Identity?.Name == "original"
                    && field.Grant.Scope.ActorId == "original"
                    && field.Grant is { Audience: Authority.Audience, CompletionFeed.ReceiverId: "original" }
                    && ReferenceEquals(field.Grant.Encryption, encryption)
                    && field.Method == "POST"
                    && field.SchemaId == ScimDeviceSchemas.EndpointApp.Id
                    && field.Attribute == "clientToken"
                    && (!field.Historical || enrollment.AllowHistory);
            });

        _authority.CanRun = true;

        return enrollment;
    }

    private async Task<string> AcceptEncryptedEnrollmentAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "EndpointApps",
            new AsyncSend(Enrollment)
            {
                Async = true,
                Wait = 1,
            },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);

        return "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single();
    }

    private async Task<EncryptedCompletion> CompleteEncryptedEnrollmentAsync(
        EncryptedEnrollment enrollment,
        CancellationToken cancellationToken
    )
    {
        var route = await AcceptEncryptedEnrollmentAsync(cancellationToken);
        var ciphertext = await ResultAsync(route, cancellationToken);
        var resource = (await DecryptCompletionAsync(enrollment, ciphertext)).GetProperty("response");

        return new EncryptedCompletion(
            route,
            ciphertext,
            resource
                .GetProperty("id")
                .GetString(),
            resource
                .GetProperty("clientToken")
                .GetString());
    }

    private async Task<string> RestartAndReadCompletionTagAsync(
        string route,
        CancellationToken cancellationToken
    )
    {
        await RestartAsync(cancellationToken);
        using var head = await SendAsync(HttpMethod.Head, route, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, head.StatusCode);

        return Assert
            .IsType<EntityTagHeaderValue>(head.Headers.ETag, exactMatch: false)
            .ToString();
    }

    private sealed record EncryptedCompletion(
        string Route,
        string Ciphertext,
        string? Id,
        string? Secret
    );

    /// <summary>Recipient key, completion encryption and the policy calls of one encrypted enrollment.</summary>
    private sealed class EncryptedEnrollment : IDisposable
    {
        private readonly RSA _recipient = RSA.Create(2048);

        internal EncryptedEnrollment()
        {
            Encryption = new ScimSetEncryption(new RsaSecurityKey(_recipient));
        }

        internal ScimSetEncryption Encryption { get; }

        internal ConcurrentQueue<ScimCompletionCredentialField> Seen { get; } = new();

        internal bool AllowHistory { get; set; } = true;

        public void Dispose() => _recipient.Dispose();
    }
}
