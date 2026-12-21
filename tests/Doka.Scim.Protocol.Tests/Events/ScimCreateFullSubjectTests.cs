using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimCreateFullSubjectTests
{
    private const string EventUri = "urn:ietf:params:scim:event:prov:create:full";
    private const string Alias = "/directory/alias-12";

    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    public static TheoryData<string, string, bool> SignSubjectIdDiffersFromTheCreatedIdCases => new()
    {
        { "record-a", "record-A", false },
        { "record-B", "record-A", true },
        { "\u00e9", $"e{(char)0x0301}", false },
    };

    public static TheoryData<string, string, bool> VerifyAsyncSubjectIdDiffersFromTheCreatedIdCases => new()
    {
        { "record-a", "record-A", false },
        { "record-B", "record-A", true },
        { "\u00e9", $"e{(char)0x0301}", false },
    };

    [Fact]
    public void Provisioning_CreatedResourceWithMixedCaseNames_ReturnsTheFullCreateEvent()
    {
        // Arrange
        var data = Data("record-A", true);

        // Act
        var events = ScimSecurityEvents.Provisioning("POST", null, data);

        // Assert
        Assert.NotNull(events[EventUri]);
    }

    [Theory]
    [InlineData("record-A", "record-A", true)]
    [InlineData(null, "record-A", true)]
    public async Task VerifyAsync_SubjectIdAbsentOrEqualSignedByTheCodec_ReturnsTheSubjectUri(
        string? subjectId,
        string createdId,
        bool mixedNames
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var token = Sign(Events(Data(createdId, mixedNames)), signing, subjectId);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(token, "issuer", "receiver", key);

        // Assert
        Assert.Equal(
            Alias,
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());
    }

    [Theory]
    [InlineData("record-A", "record-A", true)]
    [InlineData(null, "record-A", true)]
    public async Task VerifyAsync_SubjectIdAbsentOrEqualSignedIndependently_ReturnsTheSubjectUri(
        string? subjectId,
        string createdId,
        bool mixedNames
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(Events(Data(createdId, mixedNames)), Subject(subjectId), signing);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key);

        // Assert
        Assert.Equal(
            Alias,
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(SignSubjectIdDiffersFromTheCreatedIdCases))]
    public void Sign_SubjectIdDiffersFromTheCreatedId_ThrowsWithoutEchoingTheSubjectId(
        string subjectId,
        string createdId,
        bool mixedNames
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = Events(Data(createdId, mixedNames));

        // Act
        var error = Record.Exception(() => Sign(events, signing, subjectId));

        // Assert
        var outbound = Assert.IsType<ArgumentException>(error);
        Assert.DoesNotContain(subjectId, outbound.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(VerifyAsyncSubjectIdDiffersFromTheCreatedIdCases))]
    public async Task VerifyAsync_SubjectIdDiffersFromTheCreatedId_ThrowsWithoutEchoingTheCreatedId(
        string subjectId,
        string createdId,
        bool mixedNames
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(Events(Data(createdId, mixedNames)), Subject(subjectId), signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        var inbound = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.DoesNotContain(createdId, inbound.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ID")]
    [InlineData("Schemas")]
    [InlineData("relativeSchema")]
    [InlineData("duplicateSchema")]
    public void Provisioning_InvalidSchemaOrAmbiguousAttribute_ThrowsArgumentException(
        string alias
    )
    {
        // Arrange
        var data = InvalidData(alias);

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Provisioning("POST", null, data));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("ID")]
    [InlineData("Schemas")]
    [InlineData("relativeSchema")]
    [InlineData("duplicateSchema")]
    public void Sign_InvalidSchemaOrAmbiguousAttribute_ThrowsArgumentException(
        string alias
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256);
        var events = InvalidEvents(alias);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/alias",
            events,
            s_issuedAt,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("ID")]
    [InlineData("Schemas")]
    [InlineData("relativeSchema")]
    [InlineData("duplicateSchema")]
    public async Task VerifyAsync_InvalidSchemaOrAmbiguousAttribute_ThrowsScimProtocolException(
        string alias
    )
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var subject = new JsonObject
        {
            ["format"] = "scim",
            ["uri"] = "/Users/alias",
        };

        var independent = SignIndependently(InvalidEvents(alias), subject, signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        Assert.IsType<ScimProtocolException>(error, exactMatch: false);
    }

    [Fact]
    public async Task VerifyAsync_AgreedAdditionalSubjectMember_DoesNotBecomeTheRegisteredId()
    {
        // Arrange
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(ecdsa);
        var data = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
            ["id"] = "resource",
        };

        var agreement = new ScimSetEventPolicy
        {
            SelectOutboundIdentifiers = _ => new JsonObject { ["ID"] = "alternate" },
            AllowsSubjectIdentifier = (name, value) => name == "ID" && value.ValueEquals("alternate"),
        };

        var wire = ScimSetCodec.Sign(
            "issuer",
            "receiver",
            null,
            "/Users/alias",
            ScimSecurityEvents.Provisioning("POST", null, data),
            s_issuedAt,
            null,
            new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256),
            agreement);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(wire, "issuer", "receiver", key, eventPolicy: agreement);

        // Assert
        Assert.False(
            claims
                .GetProperty("sub_id")
                .TryGetProperty("id", out _));
    }

    private static JsonObject Data(
        string createdId,
        bool mixedNames
    ) => new()
    {
        [mixedNames
            ? "sChEmAs"
            : "schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
        [mixedNames
            ? "ID"
            : "id"] = createdId,
    };

    private static JsonObject Events(
        JsonObject data
    ) => new()
    {
        [EventUri] = new JsonObject { ["data"] = data },
        ["urn:ietf:params:scim:event:prov:create:notice"] = new JsonObject { ["attributes"] = new JsonArray("id") },
    };

    private static JsonObject Subject(
        string? subjectId
    )
    {
        var sub = new JsonObject
        {
            ["format"] = "scim",
            ["uri"] = Alias,
            ["externalId"] = "independent",
        };

        if (subjectId is not null)
        {
            sub["id"] = subjectId;
        }

        return sub;
    }

    private static JsonObject InvalidData(
        string alias
    )
    {
        var data = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
            ["id"] = "fixture",
        };

        switch (alias)
        {
            case "relativeSchema": data["schemas"] = new JsonArray("relative"); break;
            case "duplicateSchema":
                data["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, ScimIdentitySchemas.User.Id); break;
            default:
                data[alias] = alias == "ID"
                    ? JsonValue.Create("fixture")
                    : new JsonArray(ScimIdentitySchemas.User.Id); break;
        }

        return data;
    }

    private static JsonObject InvalidEvents(
        string alias
    ) => new() { [ScimEventUris.CreateFull] = new JsonObject { ["data"] = InvalidData(alias) } };

    private static string Sign(
        JsonObject events,
        SigningCredentials signing,
        string? subjectId
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        null,
        Alias,
        events,
        s_issuedAt,
        null,
        signing,
        new ScimSetEventPolicy
        {
            SelectOutboundIdentifiers = _ => subjectId is null
                ? null
                : new JsonObject { ["id"] = subjectId },
        });

    private static string SignIndependently(
        JsonObject events,
        JsonObject subject,
        SigningCredentials signing
    )
    {
        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "receiver",
            ["jti"] = "fixture",
            ["iat"] = 1,
            ["sub_id"] = subject,
            ["events"] = events,
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }
}
