using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed class ScimSetProfileTests
{
    private const string EventPrefix = "urn:ietf:params:scim:event:";
    private const string Supplement = "urn:example:optional-description";

    private static readonly DateTimeOffset s_issued = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    private static readonly ScimSetEventPolicy s_receiver = new() { Clock = new IssueTimeClock() };

    private static readonly ScimSetEventPolicy s_agreement = new()
    {
        Clock = new IssueTimeClock(),
        CanIgnoreSupplement = (name, _) => name == Supplement,
    };

    [Theory]
    [MemberData(nameof(KnownEvents))]
    public async Task VerifyAsync_KnownEventSigned_AcceptsTheEvent(
        string suffix
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var token = Sign(KnownEvent(suffix), key);

        // Act
        var accepted = await ScimSetCodec.VerifyAsync(token, "iss", "aud", key, eventPolicy: s_receiver);

        // Assert
        Assert.True(
            accepted
                .GetProperty("events")
                .TryGetProperty(EventPrefix + suffix, out _));
    }

    [Theory]
    [MemberData(nameof(KnownEvents))]
    public async Task VerifyAsync_SupplementWithoutAgreement_Rejects(
        string suffix
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var events = KnownEvent(suffix);
        events[Supplement] = new JsonObject();
        var mixed = Sign(events, key);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            mixed,
            "iss",
            "aud",
            key,
            eventPolicy: s_receiver));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [MemberData(nameof(KnownEvents))]
    public async Task VerifyAsync_SupplementWithAgreement_AcceptsTheKnownEvent(
        string suffix
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var events = KnownEvent(suffix);
        events[Supplement] = new JsonObject();
        var mixed = Sign(events, key);

        // Act
        var accepted = await ScimSetCodec.VerifyAsync(mixed, "iss", "aud", key, eventPolicy: s_agreement);

        // Assert
        Assert.True(
            accepted
                .GetProperty("events")
                .TryGetProperty(EventPrefix + suffix, out _));
    }

    [Theory]
    [MemberData(nameof(KnownEvents))]
    public void Sign_KnownEventWithSubjectIdentifier_Throws(
        string suffix
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var events = KnownEvent(suffix);
        events[Supplement] = new JsonObject();
        Assert
            .IsType<JsonNode>(events[EventPrefix + suffix], exactMatch: false)["sub_id"] = new JsonObject();

        // Act
        var error = Record.Exception(() => Sign(events, key));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [MemberData(nameof(KnownEvents))]
    public async Task VerifyAsync_ForgedKnownEventWithSubjectIdentifier_RejectsDespiteTheAgreement(
        string suffix
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var events = KnownEvent(suffix);
        events[Supplement] = new JsonObject();
        var parts = Sign(events, key)
            .Split('.');

        Assert
            .IsType<JsonNode>(events[EventPrefix + suffix], exactMatch: false)["sub_id"] = new JsonObject();

        var modified = Assert
            .IsType<JsonNode>(JsonNode.Parse(Base64UrlEncoder.DecodeBytes(parts[1])), exactMatch: false)
            .AsObject();

        modified["events"] = events.DeepClone();
        parts[1] = Base64UrlEncoder.Encode(modified.ToJsonString());
        parts[2] = Base64UrlEncoder.Encode(
            signer.SignData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), HashAlgorithmName.SHA256));

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(
            string.Join('.', parts),
            "iss",
            "aud",
            key,
            eventPolicy: s_agreement));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [InlineData(ScimSetEncryptionProfile.RsaCbc)]
    [InlineData(ScimSetEncryptionProfile.RsaGcm)]
    [InlineData(ScimSetEncryptionProfile.EcdhGcm)]
    public async Task VerifyAsync_EncryptedSetWithTheTrustedInnerKey_ReturnsTheEvents(
        ScimSetEncryptionProfile profile
    )
    {
        // Arrange
        using var set = new EncryptedSet(profile);

        // Act
        var verified = await set.Binding.VerifyAsync(
            set.Token,
            "issuer",
            "audience",
            set.SigningKey,
            eventPolicy: s_receiver);

        // Assert
        Assert.Equal(
            2,
            verified
                .GetProperty("events")
                .EnumerateObject()
                .Count());
    }

    [Theory]
    [InlineData(ScimSetEncryptionProfile.RsaCbc)]
    [InlineData(ScimSetEncryptionProfile.RsaGcm)]
    [InlineData(ScimSetEncryptionProfile.EcdhGcm)]
    public async Task VerifyAsync_EncryptedSetWithAnUntrustedInnerKey_Rejects(
        ScimSetEncryptionProfile profile
    )
    {
        // Arrange
        using var set = new EncryptedSet(profile);
        using var unrelated = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        // Act
        var error = await Record.ExceptionAsync(() => set.Binding.VerifyAsync(
            set.Token,
            "issuer",
            "audience",
            new ECDsaSecurityKey(unrelated),
            eventPolicy: s_receiver));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [InlineData(ScimSetEncryptionProfile.RsaCbc)]
    [InlineData(ScimSetEncryptionProfile.RsaGcm)]
    [InlineData(ScimSetEncryptionProfile.EcdhGcm)]
    public async Task VerifyAsync_EncryptedSetForAnotherAudience_Rejects(
        ScimSetEncryptionProfile profile
    )
    {
        // Arrange
        using var set = new EncryptedSet(profile);

        // Act
        var error = await Record.ExceptionAsync(() => set.Binding.VerifyAsync(
            set.Token,
            "issuer",
            "another audience",
            set.SigningKey,
            eventPolicy: s_receiver));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Theory]
    [InlineData(ScimSetEncryptionProfile.RsaCbc)]
    [InlineData(ScimSetEncryptionProfile.RsaGcm)]
    [InlineData(ScimSetEncryptionProfile.EcdhGcm)]
    public async Task VerifyAsync_TamperedAuthenticationTag_Rejects(
        ScimSetEncryptionProfile profile
    )
    {
        // Arrange
        using var set = new EncryptedSet(profile);
        var pieces = set.Token.Split('.');
        var original = Base64UrlEncoder.DecodeBytes(pieces[4]);
        original[0] ^= 1;
        pieces[4] = Base64UrlEncoder.Encode(original);

        // Act
        var error = await Record.ExceptionAsync(() => set.Binding.VerifyAsync(
            string.Join('.', pieces),
            "issuer",
            "audience",
            set.SigningKey,
            eventPolicy: s_receiver));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    public static TheoryData<string> KnownEvents() =>
    [
        "feed:add",
        "feed:remove",
        "prov:activate",
        "prov:deactivate",
        "prov:delete",
        "prov:create:full",
        "prov:create:notice",
        "prov:patch:full",
        "prov:patch:notice",
        "prov:put:full",
        "prov:put:notice",
        "misc:asyncresp",
    ];

    private static JsonObject KnownEvent(
        string suffix
    ) => suffix switch
    {
        "misc:asyncresp" => ScimSecurityEvents.Completed("DELETE", 204, "https://issuer.example/Users/1", null),
        "prov:create:notice" or "prov:patch:notice" or "prov:put:notice" => new JsonObject
        {
            [EventPrefix + suffix] = new JsonObject { ["attributes"] = new JsonArray("displayName") },
        },
        "prov:patch:full" => ScimSecurityEvents.Provisioning(
            "PATCH",
            null,
            new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                ["Operations"] = new JsonArray(
                    new JsonObject
                    {
                        ["op"] = "remove",
                        ["path"] = "displayName",
                    }),
            }),
        "prov:create:full" or "prov:put:full" => ScimSecurityEvents.Provisioning(
            suffix == "prov:create:full"
                ? "POST"
                : "PUT",
            null,
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["id"] = "1",
            }),
        _ => ScimSecurityEvents.Transition("urn:ietf:params:scim:event:" + suffix),
    };

    private static string Sign(
        JsonObject events,
        SecurityKey key
    ) => ScimSetCodec.Sign(
        "iss",
        "aud",
        "txn",
        "/Users/1",
        events,
        s_issued,
        new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

    private sealed class EncryptedSet : IDisposable
    {
        private readonly ECDsa _receiverEc = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly RSA _recipient = RSA.Create(2048);
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        internal EncryptedSet(
            ScimSetEncryptionProfile profile
        )
        {
            SigningKey = new ECDsaSecurityKey(_signer);
            SecurityKey receiverKey = profile == ScimSetEncryptionProfile.EcdhGcm
                ? new ECDsaSecurityKey(_receiverEc)
                : new RsaSecurityKey(_recipient);

            Binding = new ScimSetEncryption(receiverKey, profile);
            var signed = ScimSetCodec.Sign(
                "issuer",
                "audience",
                "txn",
                "/Users/1",
                ScimSecurityEvents.Provisioning(
                    "PUT",
                    ["displayName"],
                    new JsonObject
                    {
                        ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                        ["displayName"] = "One",
                    }),
                s_issued,
                new SigningCredentials(SigningKey, SecurityAlgorithms.EcdsaSha256));

            Token = Binding.Encrypt(signed);
        }

        internal ECDsaSecurityKey SigningKey { get; }
        internal ScimSetEncryption Binding { get; }
        internal string Token { get; }

        public void Dispose()
        {
            _recipient.Dispose();
            _receiverEc.Dispose();
            _signer.Dispose();
        }
    }

    // WHY: The receiver validates the SET lifetime against its clock; a clock fixed at the issue time keeps the
    // verification independent of when the test runs.
    private sealed class IssueTimeClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => s_issued;
    }
}
