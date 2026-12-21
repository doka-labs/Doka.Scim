using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimCatalogKeyTests
{
    private const string PersistedKey = "DA4B409D3E51C948399620CEF9495F7231FE9E190311B933F0DF6112DB470607";

    private static readonly ScimResourceTypeDefinition s_group = new("Group", "/Teams", ScimIdentitySchemas.Group);

    private static readonly ScimResourceTypeDefinition s_user = new("User", "/People", ScimIdentitySchemas.User);

    [Fact]
    public void ForCatalog_GroupRegisteredBeforeUser_ReturnsThePersistedSourceKey()
    {
        // Act
        var key = ScimScopedKey.ForCatalog([s_group, s_user]);

        // Assert
        Assert.Equal(PersistedKey, key);
    }

    [Fact]
    public void ForCatalog_UserRegisteredBeforeGroup_ReturnsThePersistedSourceKey()
    {
        // Act
        var key = ScimScopedKey.ForCatalog([s_user, s_group]);

        // Assert
        Assert.Equal(PersistedKey, key);
    }

    [Fact]
    public void ForCatalog_UserUnderAnotherEndpoint_ReturnsADifferentKey()
    {
        // Act
        var key = ScimScopedKey.ForCatalog([s_group, ScimIdentityResourceTypes.User]);

        // Assert
        Assert.NotEqual(PersistedKey, key);
    }

    [Fact]
    public void ForCatalog_NoRegistrations_ReturnsTheDigestOfTheEmptyInput()
    {
        // Act
        var key = ScimScopedKey.ForCatalog([]);

        // Assert
        Assert.Equal("E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855", key);
    }
}
