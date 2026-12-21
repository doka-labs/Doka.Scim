using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task GetAsyncResult_ExecutionAuthorityPermanentlyLost_CompletesWith403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptRevokedUserAsync(cancellationToken);
        _authority.PermanentDenial = true;

        // Act
        var original = await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(original, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "403",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetUser_SubjectOfAPermanentlyDeniedCreate_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptRevokedUserAsync(cancellationToken);
        _authority.PermanentDenial = true;
        var claims = await ScimSetCodec.VerifyAsync(
            await ResultAsync("AsyncResults/" + txn, cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        var subject = Assert.IsType<string>(
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString(),
            exactMatch: false);

        // Act
        using var lookup = await SendAsync(HttpMethod.Get, subject.TrimStart('/'), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
    }

    private async Task<string> AcceptRevokedUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"revoked"}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        using var pending = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);

        return txn;
    }
}
