using System.Text.Json;
using Doka.Scim.Protocol.Projection;

namespace Doka.Scim.Protocol.Tests.Projection;

public sealed partial class ScimResourceProjectionTests
{
    private const string Enterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private const string AlternateEnterprise = "urn:ietf:params:scim:schemas:extension:ENTERPRISE:2.0:User";

    private const string StoredUser = """
        {
          "schemas": ["urn:ietf:params:scim:schemas:core:2.0:User",
          "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],
          "id": "person-A", "userName": "alice", "password": "unreturnable",
          "emails": [{"type":"work","value":"example","internal":true}],
          "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User": {"department":"planning"}
        }
        """;

    [Fact]
    public void Apply_UserWithEmptyDisplayName_OmitsDisplayName()
    {
        // Arrange
        var projection = DisplayNameProjection("User");

        // Act
        var result = projection.Apply(DisplayNameResource(string.Empty));

        // Assert
        Assert.False(result.ContainsKey("displayName"));
    }

    [Theory]
    [InlineData("User", " ")]
    [InlineData("User", "Ada Example")]
    [InlineData("Group", "")]
    [InlineData("Asset", "")]
    public void Apply_DisplayNameReturnedByTheRegisteredSchema_KeepsTheStoredText(
        string name,
        string stored
    )
    {
        // Arrange
        var projection = DisplayNameProjection(name);

        // Act
        var result = projection.Apply(DisplayNameResource(stored));

        // Assert
        Assert.True(result.ContainsKey("displayName"));
        Assert.Equal(
            stored,
            result["displayName"]
                ?.GetValue<string>());
    }

    [Fact]
    public void Apply_SuppliedExtensionFieldWhoseSchemaUrnExtendsARequestOnlyAttributePath_OmitsThatAttribute()
    {
        // Arrange
        const string schema = "urn:example:asset";
        const string extension = "urn:example:asset:details.other";
        var type = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                schema,
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "details",
                        ScimAttributeType.Complex,
                        returned: ScimReturned.Request,
                        subAttributes: [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                ]),
            [
                new ScimSchemaExtension(
                    new ScimSchemaDefinition(
                        extension,
                        "Other",
                        [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                    false),
            ]);

        using var data = JsonDocument.Parse(
            """
            {"id":"asset","schemas":["urn:example:asset","urn:example:asset:details.other"],
             "details":{"label":"request only"},"urn:example:asset:details.other":{"label":"supplied"}}
            """);

        var projection = new ScimResourceProjection(
            type,
            _ => true,
            (_, _) => true,
            suppliedAttributes: [extension + ":label"]);

        // Act
        var result = projection.Apply(data.RootElement);

        // Assert
        Assert.False(result.ContainsKey("details"));
        Assert.Equal(
            "supplied",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result[extension], exactMatch: false)["label"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public void AllowsSchema_NullSchema_ThrowsArgumentNullException()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var error = Record.Exception(() => projection.AllowsSchema(null!));

        // Assert
        var argument = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("schema", argument.ParamName);
    }

    [Fact]
    public void AllowsField_NullSchema_ThrowsArgumentNullException()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var error = Record.Exception(() => projection.AllowsField(null!, "userName"));

        // Assert
        var argument = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("schema", argument.ParamName);
    }

    [Fact]
    public void AllowsField_NullPath_ThrowsArgumentNullException()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var error = Record.Exception(() => projection.AllowsField(ScimIdentityResourceTypes.User.BaseSchema.Id, null!));

        // Assert
        var argument = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("path", argument.ParamName);
    }

    [Fact]
    public void IncludesField_NullSchema_ThrowsArgumentNullException()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var error = Record.Exception(() => projection.IncludesField(null!, "userName"));

        // Assert
        var argument = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("schema", argument.ParamName);
    }

    [Fact]
    public void IncludesField_NullPath_ThrowsArgumentNullException()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var error = Record.Exception(()
            => projection.IncludesField(ScimIdentityResourceTypes.User.BaseSchema.Id, null!));

        // Assert
        var argument = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("path", argument.ParamName);
    }

    [Fact]
    public void AllowsSchema_UnknownSchema_ReturnsFalse()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var allowed = projection.AllowsSchema("urn:example:unknown");

        // Assert
        Assert.False(allowed);
    }

    [Fact]
    public void AllowsField_UnknownPath_ReturnsFalse()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var allowed = projection.AllowsField(ScimIdentityResourceTypes.User.BaseSchema.Id, "unknown");

        // Assert
        Assert.False(allowed);
    }

    [Fact]
    public void IncludesField_UnknownPath_ReturnsFalse()
    {
        // Arrange
        var projection = UnrestrictedUser();

        // Act
        var included = projection.IncludesField(ScimIdentityResourceTypes.User.BaseSchema.Id, "unknown");

        // Assert
        Assert.False(included);
    }

    [Fact]
    public void Apply_RegisteredAndDifferentlySpelledExtension_KeepsOnlyTheRegisteredObjectAndSchema()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var projection = UnrestrictedUser();
        var source = new JsonObject
        {
            ["schemas"] = new JsonArray(type.BaseSchema.Id, Enterprise, AlternateEnterprise),
            [Enterprise] = new JsonObject { ["department"] = "registered" },
            [AlternateEnterprise] = new JsonObject { ["department"] = "unregistered" },
        };

        // Act
        var result = projection.Apply(JsonSerializer.SerializeToElement(source));

        // Assert
        Assert.Equal(
            "registered",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result[Enterprise], exactMatch: false)["department"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            2,
            Assert
                .IsType<JsonNode>(result["schemas"], exactMatch: false)
                .AsArray()
                .Count);

        Assert.False(result.ContainsKey(AlternateEnterprise));
    }

    [Fact]
    public void Apply_OnlyDifferentlySpelledExtension_DoesNotReturnItAsTheRegisteredExtension()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var projection = UnrestrictedUser();
        var source = new JsonObject
        {
            ["schemas"] = new JsonArray(type.BaseSchema.Id, AlternateEnterprise),
            [AlternateEnterprise] = new JsonObject { ["department"] = "unregistered" },
        };

        // Act
        var result = projection.Apply(JsonSerializer.SerializeToElement(source));

        // Assert
        Assert.False(result.ContainsKey(Enterprise));
        Assert.Single(
            Assert
                .IsType<JsonNode>(result["schemas"], exactMatch: false)
                .AsArray());
    }

    [Fact]
    public void Apply_ExtensionSchemaAndOneSubAttributeDenied_HidesExtensionSchemaMembershipAndThatMember()
    {
        // Arrange
        using var document = JsonDocument.Parse(StoredUser);
        var projection = new ScimResourceProjection(
            ScimIdentityResourceTypes.User,
            id => id != Enterprise,
            (_, path) => path != "emails.value");

        // Act
        var result = projection.Apply(document.RootElement);

        // Assert
        Assert.Equal(
            "alice",
            Assert
                .IsType<JsonNode>(result["userName"], exactMatch: false)
                .GetValue<string>());

        Assert.False(result.ContainsKey(Enterprise));
        Assert.Single(
            Assert
                .IsType<JsonNode>(result["schemas"], exactMatch: false)
                .AsArray());

        Assert.False(result.ContainsKey("password"));
        Assert.Single(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result["emails"], exactMatch: false)[0],
                    exactMatch: false)
                .AsObject());

        Assert.Equal(
            "work",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(result["emails"], exactMatch: false)[0],
                            exactMatch: false)["type"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public void Apply_OneLeafSelected_KeepsIdentityAndDropsSiblingValues()
    {
        // Arrange
        using var document = JsonDocument.Parse(StoredUser);
        var projection = new ScimResourceProjection(
            ScimIdentityResourceTypes.User,
            _ => true,
            (_, _) => true,
            ["EMAILS.VALUE", "password"]);

        // Act
        var result = projection.Apply(document.RootElement);

        // Assert
        Assert.Equal(
            "person-A",
            Assert
                .IsType<JsonNode>(result["id"], exactMatch: false)
                .GetValue<string>());

        Assert.False(result.ContainsKey("userName"));
        Assert.False(result.ContainsKey("password"));
        Assert.Single(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result["emails"], exactMatch: false)[0],
                    exactMatch: false)
                .AsObject());

        Assert.Equal(
            "example",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(result["emails"], exactMatch: false)[0],
                            exactMatch: false)["value"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public void Apply_QualifiedExtensionFieldAndIdExcluded_KeepsIdAndOtherAuthorizedFields()
    {
        // Arrange
        using var document = JsonDocument.Parse(StoredUser);
        var projection = new ScimResourceProjection(
            ScimIdentityResourceTypes.User,
            _ => true,
            (_, _) => true,
            excludedAttributes: [Enterprise + ":department", "id"]);

        // Act
        var result = projection.Apply(document.RootElement);

        // Assert
        Assert.False(result.ContainsKey(Enterprise));
        Assert.Equal(
            "person-A",
            Assert
                .IsType<JsonNode>(result["id"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "alice",
            Assert
                .IsType<JsonNode>(result["userName"], exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public void Constructor_AttributesTogetherWithExcludedAttributes_ThrowsInvalidValue()
    {
        // Act
        var error = Record.Exception(() => new ScimResourceProjection(
            ScimIdentityResourceTypes.User,
            _ => true,
            (_, _) => true,
            ["id"],
            ["emails"]));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, protocolError.Status);
        Assert.Equal("invalidValue", protocolError.ScimType);
    }

    [Fact]
    public void Apply_IdDenied_ThrowsNotFound()
    {
        // Arrange
        using var document = JsonDocument.Parse(StoredUser);
        var projection = new ScimResourceProjection(
            ScimIdentityResourceTypes.User,
            _ => true,
            (_, path) => path != "id");

        var resource = document.RootElement;

        // Act
        var error = Record.Exception(() => projection.Apply(resource));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(404, protocolError.Status);
    }

    private static ScimResourceProjection UnrestrictedUser() => new(
        ScimIdentityResourceTypes.User,
        _ => true,
        (_, _) => true);

    private static ScimResourceProjection DisplayNameProjection(
        string name
    )
    {
        var type = name switch
        {
            "User" => ScimIdentityResourceTypes.User,
            "Group" => ScimIdentityResourceTypes.Group,
            _ => new ScimResourceTypeDefinition(
                "Asset",
                "/Assets",
                new ScimSchemaDefinition(
                    "urn:example:Asset",
                    "Asset",
                    [new ScimAttributeDefinition("displayName", ScimAttributeType.Text)])),
        };

        return new ScimResourceProjection(type, _ => true, (_, _) => true, ["displayName"]);
    }

    private static JsonElement DisplayNameResource(
        string stored
    ) => JsonSerializer.SerializeToElement(
        new
        {
            id = "test",
            displayName = stored,
        });
}
