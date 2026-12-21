using System.Runtime.CompilerServices;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task GetAsyncResult_SuccessBodyDisabledWithAgreedRetrieval_Completes201WithoutAResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        var encryption = await ArrangeBodylessAgreedEnrollmentAsync(recipient, new StrongBox<int>(), cancellationToken);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        var outcome = await ReadEncryptedCompletionAsync(encryption, route, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            outcome
                .GetProperty("status")
                .GetString());

        Assert.False(outcome.TryGetProperty("response", out _));
    }

    [Fact]
    public async Task GetAsyncResult_SuccessBodyDisabledWithAgreedRetrieval_NeverAsksTheCredentialPolicy()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        var disclosures = new StrongBox<int>();
        await ArrangeBodylessAgreedEnrollmentAsync(recipient, disclosures, cancellationToken);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        await ResultAsync(route, cancellationToken);

        // Assert
        Assert.Equal(0, Volatile.Read(ref disclosures.Value));
    }

    [Fact]
    public async Task GetAsyncResult_SuccessBodyDisabledWithAgreedRetrieval_StoresTheEnrollmentCredential()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        await ArrangeBodylessAgreedEnrollmentAsync(recipient, new StrongBox<int>(), cancellationToken);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        await ResultAsync(route, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        Assert.True(
            await di
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimDeviceCredentialRecord>()
                .AnyAsync(cancellationToken));
    }

    [Fact]
    public async Task GetAsyncResult_BodylessCompletionWithoutACredentialPolicy_ReturnsTheOriginalToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        await ArrangeBodylessAgreedEnrollmentAsync(recipient, new StrongBox<int>(), cancellationToken);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);
        var original = await ResultAsync(route, cancellationToken);
        _authority.CompletionCredentials = null;

        // Act
        var again = await ResultAsync(route, cancellationToken);

        // Assert
        Assert.Equal(original, again);
    }

    [Fact]
    public async Task GetAsyncResult_RecipientPolicyChangedBeforeCommit_Completes403WithoutAClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        var encryption = ArrangeRecipientPolicyChangeBeforeCommit(recipient);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        var result = await ReadEncryptedCompletionAsync(encryption, route, cancellationToken);

        // Assert
        Assert.Equal(
            "403",
            result
                .GetProperty("status")
                .GetString());

        Assert.False(
            result
                .GetProperty("response")
                .TryGetProperty("clientToken", out _));
    }

    [Fact]
    public async Task GetAsyncResult_RecipientPolicyChangedBeforeCommit_RollsBackTheEnrollment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        ArrangeRecipientPolicyChangeBeforeCommit(recipient);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);

        // Act
        await ResultAsync(route, cancellationToken);

        // Assert
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Host>();
        Assert.False(
            await db
                .Set<ScimResourceRecord>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimDeviceCredentialRecord>()
                .AnyAsync(cancellationToken));
    }

    [Fact]
    public async Task GetAsyncResult_RolledBackEnrollmentAfterAKeyAndPolicyRotation_ReturnsTheOriginalErrorCompletion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var recipient = RSA.Create(2048);
        ArrangeRecipientPolicyChangeBeforeCommit(recipient);
        var route = await AcceptEndpointEnrollmentAsync(cancellationToken);
        var original = await ResultAsync(route, cancellationToken);
        using var rotated = RSA.Create(2048);
        _authority.CompletionEncryption = new ScimSetEncryption(new RsaSecurityKey(rotated));
        _authority.CompletionCredentials = new ScimCompletionCredentials("next-purpose", _ => false);

        // Act
        var again = await ResultAsync(route, cancellationToken);

        // Assert
        Assert.Equal(original, again);
    }

    /// <summary>
    /// Restarts without success bodies and with agreed enrollment retrieval; the credential policy counts every call
    /// it gets.
    /// </summary>
    private async Task<ScimSetEncryption> ArrangeBodylessAgreedEnrollmentAsync(
        RSA recipient,
        StrongBox<int> disclosures,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(new AsyncHostOptions { IncludeSuccess = false }, cancellationToken);
        var encryption = new ScimSetEncryption(new RsaSecurityKey(recipient));
        _authority.CompletionEncryption = encryption;
        _authority.CompletionFeedRevision = "feed-v1";
        _authority.CompletionCredentials = new ScimCompletionCredentials(
            "current",
            _ => Interlocked.Increment(ref disclosures.Value) > 0);

        _authority.AgreedRetrieval = true;
        _authority.CanRun = true;

        return encryption;
    }

    /// <summary>
    /// Allows the first credential disclosure and replaces the policy with a denying one while it answers.
    /// </summary>
    private ScimSetEncryption ArrangeRecipientPolicyChangeBeforeCommit(
        RSA recipient
    )
    {
        var encryption = new ScimSetEncryption(new RsaSecurityKey(recipient));
        _authority.CompletionEncryption = encryption;
        _authority.CompletionFeedRevision = "feed-v1";
        _authority.CompletionCredentials = new ScimCompletionCredentials(
            "initial",
            _ =>
            {
                _authority.CompletionCredentials = new ScimCompletionCredentials("revoked", _ => false);
                return true;
            });

        _authority.CanRun = true;

        return encryption;
    }
}
