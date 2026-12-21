using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimSetEphemeralKeyTests
{
    private static readonly DateTimeOffset s_issued = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    [Fact]
    public async Task VerifyAsync_AgreedEphemeralKey_ReturnsTheEvents()
    {
        // Arrange
        using var set = new AgreedSet();

        // Act
        var claims = await set.Binding.VerifyAsync(
            set.Token,
            "issuer",
            "audience",
            set.SigningKey,
            eventPolicy: Policy());

        // Assert
        Assert.Equal(
            "/Users/1",
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());
    }

    [Fact]
    public void Encrypt_SignedSet_CarriesTheSetOnlyAsCiphertext()
    {
        // Arrange
        using var set = new AgreedSet();

        // Act
        var parts = set.Token.Split('.');

        // Assert
        Assert.Equal(5, parts.Length);
        var header = Assert.IsType<JsonObject>(JsonNode.Parse(Base64UrlEncoder.DecodeBytes(parts[0])));
        Assert.Equal(
            "A256GCM",
            header["enc"]
                ?.GetValue<string>());

        Assert.All(
            parts,
            part =>
            {
                var text = Encoding.Latin1.GetString(Base64UrlEncoder.DecodeBytes(part));
                Assert.DoesNotContain("/Users/1", text, StringComparison.Ordinal);
                Assert.DoesNotContain(set.Signed, text, StringComparison.Ordinal);
            });
    }

    [Theory]
    [InlineData("x")]
    [InlineData("y")]
    public async Task VerifyAsync_NullEphemeralCoordinate_RejectsTheToken(
        string coordinate
    )
    {
        // Arrange
        using var set = new AgreedSet();
        var parts = set.Token.Split('.');
        var header = Assert.IsType<JsonObject>(JsonNode.Parse(Base64UrlEncoder.DecodeBytes(parts[0])));
        Assert
            .IsType<JsonObject>(header["epk"])[coordinate] = null;

        parts[0] = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(header.ToJsonString()));

        // Act
        var error = await Record.ExceptionAsync(() => set.Binding.VerifyAsync(
            string.Join('.', parts),
            "issuer",
            "audience",
            set.SigningKey,
            eventPolicy: Policy()));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    private static ScimSetEventPolicy Policy() => new() { Clock = new IssueTimeClock() };

    private sealed class AgreedSet : IDisposable
    {
        private readonly ECDsa _receiver = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        internal AgreedSet()
        {
            SigningKey = new ECDsaSecurityKey(_signer);
            Binding = new ScimSetEncryption(new ECDsaSecurityKey(_receiver), ScimSetEncryptionProfile.EcdhGcm);
            Signed = ScimSetCodec.Sign(
                "issuer",
                "audience",
                "txn",
                "/Users/1",
                ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
                s_issued,
                new SigningCredentials(SigningKey, SecurityAlgorithms.EcdsaSha256));

            Token = Binding.Encrypt(Signed);
        }

        internal string Signed { get; }

        internal ECDsaSecurityKey SigningKey { get; }
        internal ScimSetEncryption Binding { get; }
        internal string Token { get; }

        public void Dispose()
        {
            _receiver.Dispose();
            _signer.Dispose();
        }
    }

    private sealed class IssueTimeClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => s_issued;
    }
}
