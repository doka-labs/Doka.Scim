using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed partial class ScimFilterEvaluatorTests
{
    [Theory]
    [InlineData("https://example.test/scim/", "/v3/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v3/Staff")]
    [InlineData("https://example.test/scim/", "/v2/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v2/Staff")]
    public void Resolve_AddressOfACollectionWithAVersionShapedEndpoint_ReturnsItsType(
        string serviceBase,
        string endpoint
    )
    {
        // Arrange
        var collections = new VersionedCollections(serviceBase, endpoint);

        // Act
        var target = ScimMembershipTarget.Resolve(collections.Scope, collections.Address);

        // Assert
        Assert.Equal(("User", "A"), target);
    }

    [Theory]
    [InlineData("https://example.test/scim/", "/v3/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v3/Staff")]
    [InlineData("https://example.test/scim/", "/v2/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v2/Staff")]
    public void Resolve_RelativeReferenceToTheCollectionSharingTheLastSegment_ReturnsThatCollectionsType(
        string serviceBase,
        string endpoint
    )
    {
        // Arrange
        var collections = new VersionedCollections(serviceBase, endpoint);

        // Act
        var target = ScimMembershipTarget.Resolve(collections.Scope, "Staff/A");

        // Assert
        Assert.Equal(("Employee", "A"), target);
    }

    [Theory]
    [InlineData("https://example.test/scim/", "/v3/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v3/Staff")]
    [InlineData("https://example.test/scim/", "/v2/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v2/Staff")]
    public void GetAssignedKey_VersionAliasOfARegisteredCollection_ReturnsTheKeyOfItsAddress(
        string serviceBase,
        string endpoint
    )
    {
        // Arrange
        var collections = new VersionedCollections(serviceBase, endpoint);

        // Act
        var fromAddress = collections.References.GetAssignedKey(collections.Address, s_memberReference);
        var fromAlias = collections.References.GetAssignedKey(collections.Alias, s_memberReference);

        // Assert
        Assert.Equal(fromAddress, fromAlias);
    }

    [Theory]
    [InlineData("https://example.test/scim/", "/v3/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v3/Staff")]
    [InlineData("https://example.test/scim/", "/v2/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v2/Staff")]
    public void GetKey_AddressAndReferenceToTheCollectionSharingTheLastSegment_ReturnDifferentKeys(
        string serviceBase,
        string endpoint
    )
    {
        // Arrange
        var collections = new VersionedCollections(serviceBase, endpoint);

        // Act
        var fromAddress = collections.References.GetKey(collections.Address, s_memberReference);
        var fromOther = collections.References.GetKey("Staff/A", s_memberReference);

        // Assert
        Assert.NotEqual(fromAddress, fromOther);
    }

    [Theory]
    [InlineData("https://example.test/scim/", "/v3/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v3/Staff")]
    [InlineData("https://example.test/scim/", "/v2/Staff")]
    [InlineData("https://example.test/scim/v2/", "/v2/Staff")]
    public void GetAssignedKey_ReferenceToATypeTheFieldDoesNotDeclare_ThrowsScimProtocolException(
        string serviceBase,
        string endpoint
    )
    {
        // Arrange
        var collections = new VersionedCollections(serviceBase, endpoint);

        // Act
        var error = Record.Exception(() => collections.References.GetAssignedKey("Staff/A", s_memberReference));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    /// <summary>
    /// A User collection at a version-shaped endpoint next to an Employee collection at <c>/Staff</c>.
    /// </summary>
    private sealed class VersionedCollections
    {
        internal VersionedCollections(
            string serviceBase,
            string endpoint
        )
        {
            var root = new Uri(serviceBase);
            var users = new ScimResourceTypeDefinition("User", endpoint, ScimIdentitySchemas.User);
            var other = new ScimResourceTypeDefinition("Employee", "/Staff", ScimIdentitySchemas.User);
            var types = new[] { other, users, ScimIdentityResourceTypes.Group };
            Scope = new ScimProvisioningScope("tenant", "source", "admin", serviceBase: root, referenceTypes: types);
            References = new ScimReferenceComparison(root, types);
            Address = new Uri(root, endpoint.TrimStart('/') + "/A").AbsoluteUri;
            Alias = "https://example.test/scim/v9" + endpoint + "/A";
        }

        internal ScimProvisioningScope Scope { get; }

        internal ScimReferenceComparison References { get; }

        internal string Address { get; }

        internal string Alias { get; }
    }
}
