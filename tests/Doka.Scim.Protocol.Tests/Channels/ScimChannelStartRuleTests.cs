using Doka.Scim.Protocol.Channels;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelStartRuleTests
{
    [Fact]
    public void Compile_UnknownResourceType_ReportsTheType()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("Printer", ["displayName"]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channel 'hr': resource type 'Printer' is not in the catalog.", error);
    }

    [Theory]
    [InlineData("User", "favoriteColor")]
    [InlineData("User", "name.nickName")]
    [InlineData("User", ScimSchemaUris.EnterpriseUser + ":favoriteColor")]
    [InlineData("User", "employeeNumber")]
    [InlineData("Badge", ScimChannelTesting.BadgeSchema + ":color")]
    [InlineData("User", "emails[value eq \"a@example.com\"]")]
    public void Compile_UnknownFieldPath_ReportsThePath(
        string type,
        string path
    )
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant(type, [path]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal(
            $"Channel 'hr', resource type '{type}', field path '{path}': no attribute of the resource type has "
            + "this path.",
            error);
    }

    [Theory]
    [InlineData("groups")]
    [InlineData("meta.created")]
    [InlineData("groups[type eq \"direct\"]")]
    public void Compile_WriteGrantOnReadOnlyAttribute_ReportsThePath(
        string path
    )
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("User", write: [path]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal(
            $"Channel 'hr', resource type 'User', field path '{path}': the attribute is readOnly and cannot be "
            + "granted for writing.",
            error);
    }

    [Fact]
    public void Compile_TypeValueGrantOnAttributeWithoutType_ReportsThePath()
    {
        // Arrange
        const string path = "name[type eq \"home\"]";
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", [path]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal(
            $"Channel 'hr', resource type 'User', field path '{path}': a grant per type value needs a multi-valued "
            + "attribute with a 'type' sub-attribute.",
            error);
    }

    [Fact]
    public void Compile_DuplicateChannelId_ReportsTheId()
    {
        // Arrange
        var first = ScimChannelTesting.Channel("hr", ScimChannelOperations.Read);
        var second = new ScimChannel(
            "hr",
            ScimChannelKind.File,
            ScimChannelOperations.Patch,
            [ScimChannelCallerMatch.ByScheme("file", "sub", "import")],
            []);

        // Act
        var errors = ScimChannelTesting.Errors(first, second);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channel id 'hr' is declared more than once.", error);
    }

    [Fact]
    public void Compile_TwoChannelsWithIdenticalCallerMatch_ReportsBothChannels()
    {
        // Arrange
        var match = ScimChannelCallerMatch.ByIssuer("https://issuer.example", "azp", "client");
        var first = new ScimChannel("hr", ScimChannelKind.Scim, ScimChannelOperations.Read, [match], []);
        var second = new ScimChannel(
            "mail",
            ScimChannelKind.Rest,
            ScimChannelOperations.Patch,
            [ScimChannelCallerMatch.ByIssuer("https://issuer.example", "azp", "client")],
            []);

        // Act
        var errors = ScimChannelTesting.Errors(first, second);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channels 'hr' and 'mail' declare the same caller match.", error);
    }

    [Fact]
    public void Compile_SameClaimFromAnotherIssuer_IsNoIdenticalCallerMatch()
    {
        // Arrange
        var first = new ScimChannel(
            "hr",
            ScimChannelKind.Scim,
            ScimChannelOperations.Read,
            [ScimChannelCallerMatch.ByIssuer("https://one.example", "azp", "client")],
            []);

        var second = new ScimChannel(
            "mail",
            ScimChannelKind.Scim,
            ScimChannelOperations.Read,
            [ScimChannelCallerMatch.ByScheme("https://one.example", "azp", "client")],
            []);

        // Act
        var errors = ScimChannelTesting.Errors(first, second);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void Compile_ChannelWithoutOperations_ReportsTheChannel()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.None,
            new ScimChannelResourceGrant("User", ["displayName"]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channel 'hr' allows no operation.", error);
    }

    [Fact]
    public void Compile_UndefinedCompatibilityProfile_ReportsTheValue()
    {
        // Arrange
        var channel = new ScimChannel("hr", ScimChannelKind.Scim, ScimChannelOperations.Read, [], [])
        {
            CompatibilityProfile = (ScimCompatibilityProfile)7,
        };

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Equal(["Channel 'hr' names an unknown profile: 7."], errors);
    }

    [Fact]
    public void Compile_UndefinedKind_ReportsTheValue()
    {
        // Arrange
        var channel = new ScimChannel("hr", (ScimChannelKind)7, ScimChannelOperations.Read, [], []);

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Equal(["Channel 'hr' names an unknown kind: 7."], errors);
    }

    [Fact]
    public void Compile_UndefinedOperation_ReportsTheValue()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel("hr", ScimChannelOperations.Read | (ScimChannelOperations)64);

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Equal(["Channel 'hr' names an unknown operation: 65."], errors);
    }

    [Fact]
    public void Compile_CreatingChannelWithoutARequiredAttribute_ReportsTheAttribute()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Create,
            new ScimChannelResourceGrant("User", write: ["displayName", "emails"]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Equal(
            [
                "Channel 'hr' may create resources but no write grant covers: resource type 'User' requires "
                + "userName.",
            ],
            errors);
    }

    [Fact]
    public void Compile_CreatingChannelWithEveryRequiredAttributeOfOneType_ReportsNothing()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Create | ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("User", write: ["USERNAME"]),
            new ScimChannelResourceGrant("Group", write: ["members"]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void Compile_PatchingChannelWithoutARequiredAttribute_ReportsNothing()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("User", write: ["displayName"]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("urn:example:Vehicle:plate.number", "urn:example:Vehicle:plate.state")]
    [InlineData("urn:example:Vehicle:plate.state", "urn:example:Vehicle:plate.number")]
    [InlineData("displayName", "urn:example:Vehicle:plate")]
    public void Compile_CreatingChannelWithoutARequiredExtensionValue_ReportsItsFullPath(
        string granted,
        string missing
    )
    {
        // Arrange
        ScimAttributeDefinition[] children =
        [
            new("number", ScimAttributeType.Text, required: true),
            new("state", ScimAttributeType.Text, required: true),
            new("note", ScimAttributeType.Text),
        ];

        var catalog = new ScimResourceCatalog(
        [
            new ScimResourceTypeDefinition(
                "User",
                "/Users",
                ScimIdentitySchemas.User,
                [
                    new ScimSchemaExtension(
                        new ScimSchemaDefinition(
                            "urn:example:Vehicle",
                            "Vehicle",
                            [
                                new ScimAttributeDefinition(
                                    "plate",
                                    ScimAttributeType.Complex,
                                    required: true,
                                    subAttributes: children),
                            ]),
                        true),
                ]),
        ]);

        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Create,
            new ScimChannelResourceGrant("User", write: ["userName", granted]));

        List<string> errors = [];

        // Act
        _ = ScimChannelCompiler.Compile([(catalog, channel)], errors);

        // Assert
        Assert.Equal(
            [$"Channel 'hr' may create resources but no write grant covers: resource type 'User' requires {missing}."],
            errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void Constructor_BlankId_ThrowsArgumentExceptionNamingTheId(
        string id
    )
    {
        // Act
        var error = Record.Exception(() => new ScimChannel(
            id,
            ScimChannelKind.Scim,
            ScimChannelOperations.Read,
            [],
            []));

        // Assert
        Assert.Equal(
            "id",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Compile_BlankTenantId_ReportsTheChannelAndTheSetting(
        string tenant
    )
    {
        // Arrange
        var channel = OfTenant("hr", ScimChannelOperations.Read, tenant);

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Equal(["Channel 'hr' has a blank TenantId; leave it null for the default tenant."], errors);
    }

    [Fact]
    public void Compile_BlankTenantIdNextToOtherErrors_ReportsEveryErrorOfBothChannels()
    {
        // Arrange
        var first = OfTenant("hr", ScimChannelOperations.None, string.Empty);
        var second = OfTenant("mail", ScimChannelOperations.Read, " ");

        // Act
        var errors = ScimChannelTesting.Errors(first, second);

        // Assert
        Assert.Equal(
            [
                "Channel 'hr' allows no operation.",
                "Channel 'hr' has a blank TenantId; leave it null for the default tenant.",
                "Channel 'mail' has a blank TenantId; leave it null for the default tenant.",
            ],
            errors);
    }

    [Theory]
    [InlineData(null, ScimChannelRegistry.DefaultTenant)]
    [InlineData("contoso", "contoso")]
    public void Compile_TenantIdOmittedOrNamed_StartsTheChannelForThatTenant(
        string? tenant,
        string expected
    )
    {
        // Arrange
        var channel = OfTenant("hr", ScimChannelOperations.Read, tenant);

        // Act
        var registry = ScimChannelTesting.Registry(channel);

        // Assert
        var entry = Assert.Single(registry.Channels);
        Assert.Equal(expected, entry.TenantId);
    }

    private static ScimChannel OfTenant(
        string id,
        ScimChannelOperations operations,
        string? tenant
    ) => new(id, ScimChannelKind.Scim, operations, [ScimChannelCallerMatch.ByIssuer("issuer", "azp", id)], [])
    {
        TenantId = tenant,
    };
}
