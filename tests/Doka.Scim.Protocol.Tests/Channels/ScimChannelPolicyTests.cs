using Doka.Scim.Protocol.Channels;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelPolicyTests
{
    private const string User = ScimSchemaUris.User;

    [Fact]
    public void Compile_ChannelThatOnlyCreates_ReadsIdSchemasAndMetaAndNoOtherField()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "file",
            ScimChannelOperations.Create,
            new ScimChannelResourceGrant("User", write: ["userName"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanReadField(User, "id"));
        Assert.True(policy.CanReadField(User, "schemas"));
        Assert.True(policy.CanReadField(User, "meta"));
        Assert.False(policy.CanReadField(User, "userName"));
    }

    [Fact]
    public void Compile_PairingMethodFieldGranted_WritesItUnderThePairingMethodSchema()
    {
        // Arrange
        const string path = ScimSchemaUris.PairingJustWorks + ":key";
        var channel = new ScimChannel(
            "devices",
            ScimChannelKind.Scim,
            ScimChannelOperations.Patch,
            [],
            [new ScimChannelResourceGrant("Device", [path], [path])]);

        List<string> errors = [];

        // Act
        var policies = ScimChannelCompiler.Compile([(ScimResourceCatalog.Standard, channel)], errors);

        // Assert
        Assert.Empty(errors);
        var policy = policies[0]
            .Policy
            .For(ScimDeviceResourceTypes.Device);

        Assert.NotNull(policy);
        Assert.True(policy.CanWriteField(ScimSchemaUris.PairingJustWorks, "key"));
        Assert.False(policy.CanWriteField(ScimSchemaUris.Device, "key"));
    }

    [Fact]
    public void Compile_SameChannelForTwoCatalogs_GrantsTheTypeOfEachCatalog()
    {
        // Arrange
        var other = new ScimResourceTypeDefinition("User", "/Users", ScimIdentitySchemas.User);
        var first = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["displayName"]));

        var second = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["nickName"]));

        List<string> errors = [];

        // Act
        var policies = ScimChannelCompiler.Compile(
            [(ScimChannelTesting.Catalog, first), (new ScimResourceCatalog([other]), second)],
            errors);

        // Assert
        Assert.Empty(errors);
        var compiled = Assert.Single(policies);
        Assert.True(
            compiled
                .Policy
                .For(ScimIdentityResourceTypes.User)
                ?.CanReadField(User, "displayName"));

        Assert.True(
            compiled
                .Policy
                .For(other)
                ?.CanReadField(User, "nickName"));

        Assert.False(
            compiled
                .Policy
                .For(other)
                ?.CanReadField(User, "displayName"));
    }

    [Fact]
    public void Compile_SameChannelForTwoCatalogsWithOtherOperations_ReportsTheConflict()
    {
        // Arrange
        var other = new ScimResourceTypeDefinition("User", "/Users", ScimIdentitySchemas.User);
        var first = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["displayName"]));

        var second = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("User", ["nickName"]));

        List<string> errors = [];

        // Act
        _ = ScimChannelCompiler.Compile(
            [(ScimChannelTesting.Catalog, first), (new ScimResourceCatalog([other]), second)],
            errors);

        // Assert
        Assert.Equal("Channel 'hr' is declared for two catalogs with different settings.", Assert.Single(errors));
    }

    [Fact]
    public void Compile_GrantPathsInAnotherCase_KeepTheSchemaAndPathBoundaries()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            new ScimChannelResourceGrant(
                "User",
                [ScimSchemaUris.EnterpriseUser + ":DePaRtMeNt"],
                [ScimSchemaUris.EnterpriseUser + ":DIVISION"]));

        // Act
        var policy = ScimChannelTesting.Compile(channel, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(policy.CanReadField(ScimSchemaUris.EnterpriseUser, "department"));
        Assert.True(policy.CanWriteField(ScimSchemaUris.EnterpriseUser, "division"));
        Assert.False(policy.CanReadField(ScimSchemaUris.EnterpriseUser, "division"));
        Assert.False(policy.CanReadField(ScimSchemaUris.EnterpriseUser + ":extended", "department"));
        Assert.False(policy.CanReadField(User, "department"));
    }

    [Fact]
    public void FieldChecks_RepeatedChecks_AllocateNothing()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            new ScimChannelResourceGrant(
                "User",
                ["name.givenName", "emails[type eq \"work\"]", "displayName"],
                ["name.givenName", "displayName"]));

        List<string> errors = [];
        var compiled = ScimChannelCompiler
            .Compile([(ScimChannelTesting.Catalog, channel)], errors)[0].Policy;

        var policy = compiled.For(ScimIdentityResourceTypes.User)
            ?? throw new InvalidOperationException("The user type is not granted.");

        bool Check() => policy.CanReadField(User, "displayName")
            && policy.CanWriteField(User, "name.givenName")
            && policy.CanWriteValue(User, "name")
            && !policy.CanWriteField(User, "nickName")
            && policy.CanReadElement(User, "emails", "work")
            && !policy.CanWriteElement(User, "emails", "home")
            && compiled.CanReadAttribute(User, "displayName")
            && compiled.CanReadSchema(User);

        // WHY: The first check also pays one-time costs that the measured checks must not include.
        var first = Check();

        // Act
        var valid = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 1024; index++)
        {
            valid &= Check();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.True(first);
        Assert.True(valid);
        Assert.Equal(0L, allocated);
    }
}
