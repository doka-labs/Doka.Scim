namespace Doka.Scim.Tests;

public sealed class ScimUrnEquivalenceTests
{
    [Theory]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User", "URN:IETF:params:scim:schemas:core:2.0:User")]
    [InlineData("urn:example:a%2c", "urn:example:a%2C")]
    [InlineData("urn:example:x", "urn:example:x")]
    public void AreEquivalent_UrnsThatDifferOnlyInPrefixNamespaceOrEscapeCase_ReturnsTrue(
        string left,
        string right
    )
    {
        // Act
        var equivalent = ScimUrnEquivalence.AreEquivalent(left, right);

        // Assert
        Assert.True(equivalent);
    }

    [Theory]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User", "urn:ietf:params:scim:schemas:core:2.0:user")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User", "urn:ietf:PARAMS:scim:schemas:core:2.0:User")]
    [InlineData("urn:example:A%2c", "urn:example:a%2c")]
    [InlineData("urn:example:a%2c", "urn:example:a,")]
    [InlineData("https://example.test/A", "https://example.test/a")]
    public void AreEquivalent_UrnsThatDifferInTheNamespaceSpecificStringOrNoUrn_ReturnsFalse(
        string left,
        string right
    )
    {
        // Act
        var equivalent = ScimUrnEquivalence.AreEquivalent(left, right);

        // Assert
        Assert.False(equivalent);
    }
}
