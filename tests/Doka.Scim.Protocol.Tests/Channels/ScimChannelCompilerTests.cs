using Doka.Scim.Protocol.Channels;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelCompilerTests
{
    private const string User = ScimSchemaUris.User;

    [Fact]
    public void Compile_StandardAttributeGranted_ReadsThatAttributeAndNoOther()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["displayName"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanReadField(User, "displayName"));
        Assert.False(policy.CanReadField(User, "nickName"));
        Assert.False(policy.CanWriteField(User, "displayName"));
    }

    [Fact]
    public void Compile_SubAttributeGranted_ReadsTheParentOnlyAsContainer()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["name.givenName"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanReadField(User, "name.givenName"));
        Assert.True(policy.CanReadField(User, "name"));
        Assert.False(policy.CanReadField(User, "name.familyName"));
    }

    [Fact]
    public void Compile_ExtensionAttributeGranted_ReadsItUnderTheExtensionSchema()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", [ScimSchemaUris.EnterpriseUser + ":employeeNumber"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanReadSchema(ScimSchemaUris.EnterpriseUser));
        Assert.True(policy.CanReadField(ScimSchemaUris.EnterpriseUser, "employeeNumber"));
        Assert.False(policy.CanReadField(ScimSchemaUris.EnterpriseUser, "department"));
        Assert.False(policy.CanReadField(User, "employeeNumber"));
    }

    [Fact]
    public void Compile_CustomSchemaAttributeGranted_ReadsAndWritesItUnderTheCustomSchema()
    {
        // Arrange
        const string path = ScimChannelTesting.BadgeSchema + ":number";
        var channel = ScimChannelTesting.Channel(
            "badges",
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("Badge", [path], [path]));

        var type = ScimChannelTesting.Catalog.ResourceTypes.Single(type => type.Name == "Badge");

        // Act
        var policy = ScimChannelTesting.Compile(channel, type);

        // Assert
        Assert.True(policy.CanReadField(ScimChannelTesting.BadgeSchema, "number"));
        Assert.True(policy.CanWriteField(ScimChannelTesting.BadgeSchema, "number"));
    }

    [Fact]
    public void Compile_TypeValueGranted_ReadsOnlyElementsOfThatType()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "mail",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["emails[type eq \"external\"]"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanReadField(User, "emails"));
        Assert.True(policy.CanReadField(User, "emails.value"));
        Assert.True(policy.CanReadElement(User, "emails", "external"));
        Assert.False(policy.CanReadElement(User, "emails", "work"));
        Assert.False(policy.CanReadElement(User, "emails", null));
    }

    [Fact]
    public void Compile_TypeValueWriteGranted_WritesOnlyElementsOfThatType()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "mail",
            ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("User", write: ["emails[type eq \"external\"]"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanWriteElement(User, "emails", "External"));
        Assert.False(policy.CanWriteElement(User, "emails", "work"));
        Assert.False(policy.CanReadElement(User, "emails", "external"));
    }

    [Fact]
    public void Compile_TypeValueGranted_ListsOnlyThatTypeValueForTheElements()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "mail",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["emails[type eq \"external\"]"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        var types = policy.ElementTypes(User, "emails", ScimChannelFieldAccess.Read);
        Assert.NotNull(types);
        Assert.Equal(["external"], types);
        Assert.True(types.Contains("EXTERNAL"));
    }

    [Fact]
    public void Compile_SubAttributeOfATypedAttributeGranted_ReadsTheElementsOfEveryType()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "mail",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["emails.value"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Null(policy.ElementTypes(User, "emails", ScimChannelFieldAccess.Read));
        Assert.True(policy.CanReadElement(User, "emails", "work"));
        Assert.True(policy.CanReadElement(User, "emails", null));
    }

    [Fact]
    public void Compile_WriteWithoutRead_WritesTheFieldWithoutReadingIt()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "file",
            ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("User", write: ["title"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanWriteField(User, "title"));
        Assert.False(policy.CanReadField(User, "title"));
    }

    [Fact]
    public void Compile_ChannelMayRead_ReadsIdSchemasAndMetaWithoutListingThem()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["displayName"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanReadField(User, "id"));
        Assert.True(policy.CanReadField(User, "schemas"));
        Assert.True(policy.CanReadField(User, "meta.lastModified"));
        Assert.False(policy.CanWriteField(User, "id"));
    }

    [Fact]
    public void Compile_ResourceTypeNotGranted_HasNoFieldTable()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["displayName"]));

        List<string> errors = [];

        // Act
        var policies = ScimChannelCompiler.Compile([(ScimChannelTesting.Catalog, channel)], errors);

        // Assert
        Assert.Null(
            policies[0]
                .Policy
                .For(ScimIdentityResourceTypes.Group));
    }
}
