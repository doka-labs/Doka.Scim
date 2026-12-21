using System.Security.Cryptography;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimCompletionPayloadTests
{
    private const string ErrorSchema = "urn:ietf:params:scim:api:messages:2.0:Error";

    private static readonly DateTimeOffset s_issuedAt = new(
        2026,
        12,
        1,
        9,
        0,
        0,
        TimeSpan.Zero);

    [Theory]
    [InlineData("{\"schemas\":[\"urn:example:custom\"],\"id\":\"2\"}")]
    [InlineData("{\"schemas\":[\"urn:example:custom\"],\"id\":\"1\"}")]
    public void Completed_SuppliedResourceWithSchemasAndId_ReturnsTheCompletionEvent(
        string json
    )
    {
        // Arrange
        var response = Assert
            .IsType<JsonNode>(JsonNode.Parse(json), exactMatch: false)
            .AsObject();

        // Act
        var events = ScimSecurityEvents.Completed("PUT", 200, null, response);

        // Assert
        Assert.NotNull(events[ScimEventUris.AsyncResponse]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"id\":\"1\"}")]
    public void Completed_SuppliedResourceWithoutSchemas_ThrowsArgumentException(
        string json
    )
    {
        // Arrange
        var response = Assert
            .IsType<JsonNode>(JsonNode.Parse(json), exactMatch: false)
            .AsObject();

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Completed("PUT", 200, null, response));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("{\"schemas\":[\"urn:example:custom\"],\"id\":\"1\"}")]
    public void Sign_SuppliedResourceIdentifiesItsSubject_ReturnsAToken(
        string json
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = ResourceEvents(json);

        // Act
        var token = SignResource(events, signing);

        // Assert
        Assert.NotEmpty(token);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"id\":\"1\"}")]
    [InlineData("{\"schemas\":[\"urn:example:custom\"],\"id\":\"2\"}")]
    public void Sign_SuppliedResourceDoesNotIdentifyItsSubject_ThrowsArgumentException(
        string json
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = ResourceEvents(json);

        // Act
        var error = Record.Exception(() => SignResource(events, signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("{\"schemas\":[\"urn:example:custom\"],\"id\":\"1\"}")]
    public async Task VerifyAsync_SuppliedResourceIdentifiesItsSubject_ReturnsTheSubjectId(
        string json
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(ResourceEvents(json), "/People/alias", "1", signing);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key);

        // Assert
        Assert.Equal(
            "1",
            claims
                .GetProperty("sub_id")
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"id\":\"1\"}")]
    [InlineData("{\"schemas\":[\"urn:example:custom\"],\"id\":\"2\"}")]
    public async Task VerifyAsync_SuppliedResourceDoesNotIdentifyItsSubject_RejectsWithBadRequest(
        string json
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(ResourceEvents(json), "/People/alias", "1", signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, failure.Status);
    }

    [Theory]
    [InlineData("bulkId", "[]")]
    [InlineData("BulkId", "false")]
    [InlineData("location", "3")]
    [InlineData("version", "{}")]
    [InlineData("version", "null")]
    [InlineData("detail", "false")]
    [InlineData("Detail", "null")]
    [InlineData("scimType", "42")]
    public async Task VerifyAsync_KnownOptionalFieldOfAnotherType_RejectsWithBadRequest(
        string field,
        string json
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var independent = SignIndependently(FailedEvents(field, json), "/Users/1", null, signing);

        // Act
        var error = await Record.ExceptionAsync(() => ScimSetCodec.VerifyAsync(independent, "issuer", "receiver", key));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error, exactMatch: false);
        Assert.Equal(400, rejection.Status);
    }

    [Theory]
    [InlineData("bulkId", "[]")]
    [InlineData("BulkId", "false")]
    [InlineData("location", "3")]
    [InlineData("version", "{}")]
    [InlineData("version", "null")]
    [InlineData("detail", "false")]
    [InlineData("Detail", "null")]
    [InlineData("scimType", "42")]
    public void Sign_KnownOptionalFieldOfAnotherType_ThrowsArgumentException(
        string field,
        string json
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signing = new SigningCredentials(new ECDsaSecurityKey(signer), SecurityAlgorithms.EcdsaSha256);
        var events = FailedEvents(field, json);

        // Act
        var error = Record.Exception(() => ScimSetCodec.Sign(
            "issuer",
            "receiver",
            "transaction",
            "/Users/1",
            events,
            s_issuedAt,
            signing));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("detail", "false")]
    [InlineData("Detail", "null")]
    [InlineData("scimType", "42")]
    public void Completed_KnownOptionalErrorFieldOfAnotherType_ThrowsArgumentException(
        string field,
        string json
    )
    {
        // Arrange
        var response = new JsonObject
        {
            ["schemas"] = new JsonArray(ErrorSchema),
            ["status"] = "400",
            [field] = JsonNode.Parse(json),
        };

        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Completed("PUT", 400, "/Users/1", response));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task VerifyAsync_OptionalFieldsAndAdditionalData_KeepTheirOriginalMeaning(
        bool failed,
        bool extras
    )
    {
        // Arrange
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = new ECDsaSecurityKey(signer);
        var signing = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256);
        var events = ScimSecurityEvents.Completed(
            "PUT",
            failed
                ? 400
                : 200,
            extras
                ? "/Users/1"
                : null,
            Response(failed, extras),
            extras
                ? "W/\"1\""
                : null,
            extras
                ? "client-1"
                : null);

        Assert
                .IsType<JsonNode>(events[ScimEventUris.AsyncResponse], exactMatch: false)["urn:example:transport"] =
            new JsonArray(2);

        var wire = ScimSetCodec.Sign(
            "issuer",
            "receiver",
            "transaction",
            "/Users/1",
            events,
            s_issuedAt,
            signing);

        // Act
        var claims = await ScimSetCodec.VerifyAsync(wire, "issuer", "receiver", key);

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                events,
                JsonNode.Parse(
                    claims
                        .GetProperty("events")
                        .GetRawText())));
    }

    private static JsonObject ResourceEvents(
        string json
    ) => new()
    {
        [ScimEventUris.AsyncResponse] = new JsonObject
        {
            ["method"] = "PUT",
            ["status"] = "200",
            ["response"] = Assert
                .IsType<JsonNode>(JsonNode.Parse(json), exactMatch: false)
                .AsObject(),
        },
    };

    // WHY: `detail` and `scimType` belong to the error response, every other known optional field to the operation.
    private static JsonObject FailedEvents(
        string field,
        string json
    )
    {
        var error = new JsonObject
        {
            ["schemas"] = new JsonArray(ErrorSchema),
            ["status"] = "400",
        };

        var operation = new JsonObject
        {
            ["method"] = "PUT",
            ["status"] = "400",
            ["response"] = error,
        };

        var holder = field.Equals("detail", StringComparison.OrdinalIgnoreCase) || field == "scimType"
            ? error
            : operation;

        holder[field] = JsonNode.Parse(json);

        return new JsonObject { [ScimEventUris.AsyncResponse] = operation };
    }

    private static JsonObject Response(
        bool failed,
        bool extras
    )
    {
        var response = failed
            ? new JsonObject
            {
                ["schemas"] = new JsonArray(ErrorSchema),
                ["status"] = "400",
            }
            : new JsonObject
            {
                ["schemas"] = new JsonArray("urn:example:custom"),
                ["id"] = "1",
                ["detail"] = new JsonArray(1),
            };

        if (!extras)
        {
            return response;
        }

        response["scimType"] = "invalidValue";
        response["detail"] = "Fixture error.";
        response["urn:example:diagnostics"] = new JsonObject { ["info"] = 1 };

        return response;
    }

    private static string SignResource(
        JsonObject events,
        SigningCredentials signing
    ) => ScimSetCodec.Sign(
        "issuer",
        "receiver",
        "transaction",
        "/People/alias",
        events,
        s_issuedAt,
        null,
        signing,
        new ScimSetEventPolicy { SelectOutboundIdentifiers = _ => new JsonObject { ["id"] = "1" } });

    private static string SignIndependently(
        JsonObject events,
        string uri,
        string? subjectId,
        SigningCredentials signing
    )
    {
        var subject = new JsonObject
        {
            ["format"] = "scim",
            ["uri"] = uri,
        };

        if (subjectId is not null)
        {
            subject["id"] = subjectId;
        }

        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "receiver",
            ["txn"] = "transaction",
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
