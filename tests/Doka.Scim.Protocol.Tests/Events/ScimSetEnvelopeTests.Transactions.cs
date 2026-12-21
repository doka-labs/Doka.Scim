using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimSetEnvelopeTests
{
    private static readonly ScimSetEventPolicy s_correlated = new() { RequiresTransaction = true };

    [Fact]
    public void Sign_CompletionWithoutTransaction_ThrowsArgumentException()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.Completed("DELETE", 204, null, null);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/1",
            events,
            s_issued,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifyAsync_CompletionOrCorrelatedFeedWithoutTransaction_RejectsWithBadRequest(
        bool correlatedFeed
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        if (!correlatedFeed)
        {
            claims["events"] = ScimSecurityEvents.Completed("DELETE", 204, null, null);
        }

        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: correlatedFeed
                ? s_correlated
                : null));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, null), (rejection.Status, rejection.ScimType));
        Assert.Equal("Invalid security event token.", rejection.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifyAsync_CompletionOrCorrelatedFeedWithTransaction_ReturnsTheTransaction(
        bool correlatedFeed
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var claims = Claims();
        claims["txn"] = "734f0614e3274f288f93ac74119dcf78";
        if (!correlatedFeed)
        {
            claims["events"] = ScimSecurityEvents.Completed("DELETE", 204, null, null);
        }

        var token = SignIndependently(claims, new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

        // Act
        var verified = await ScimSetCodec.VerifyAsync(
            token,
            "issuer",
            "receiver",
            key,
            eventPolicy: correlatedFeed
                ? s_correlated
                : null);

        // Assert
        Assert.Equal("734f0614e3274f288f93ac74119dcf78", Text(verified, "txn"));
    }

    [Fact]
    public async Task Sign_TwoTokensOfOneTransaction_ShareTheTransactionUnderDistinctTokenIds()
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);

        // Act
        var first = ScimSetCodec.Sign(
            "issuer",
            "receiver",
            "shared",
            "/Users/1",
            Added(),
            s_issued,
            signing);

        var second = ScimSetCodec.Sign(
            "issuer",
            "receiver",
            "shared",
            "/Users/1",
            Added(),
            s_issued,
            signing);

        // Assert
        var one = await ScimSetCodec.VerifyAsync(first, "issuer", "receiver", key, eventPolicy: s_correlated);
        var other = await ScimSetCodec.VerifyAsync(second, "issuer", "receiver", key, eventPolicy: s_correlated);
        Assert.Equal("shared", Text(one, "txn"));
        Assert.Equal("shared", Text(other, "txn"));
        Assert.NotEqual(Text(one, "jti"), Text(other, "jti"));
        Assert.NotEqual(Text(one, "txn"), Text(one, "jti"));
    }

    private static JsonObject Added() => new() { [FeedAdd] = new JsonObject() };
}
