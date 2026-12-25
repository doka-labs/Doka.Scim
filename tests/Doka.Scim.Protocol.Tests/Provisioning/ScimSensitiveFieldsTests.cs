using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Provisioning;

public sealed class ScimSensitiveFieldsTests
{
    [Fact]
    public void IsSensitive_PlainField_ReturnsFalse()
    {
        // Arrange
        var field = new ScimAttributeDefinition("nickName", ScimAttributeType.Text);

        // Act
        var sensitive = ScimSensitiveFields.IsSensitive(field);

        // Assert
        Assert.False(sensitive);
    }

    [Fact]
    public void IsSensitive_ProtectedField_ReturnsTrue()
    {
        // Arrange
        var field = new ScimAttributeDefinition("token", ScimAttributeType.Text, requiresProtectedStorage: true);

        // Act
        var sensitive = ScimSensitiveFields.IsSensitive(field);

        // Assert
        Assert.True(sensitive);
    }

    [Fact]
    public void IsSensitive_WriteOnlyField_ReturnsTrue()
    {
        // Arrange
        var field = new ScimAttributeDefinition(
            "password",
            ScimAttributeType.Text,
            mutability: ScimMutability.WriteOnly);

        // Act
        var sensitive = ScimSensitiveFields.IsSensitive(field);

        // Assert
        Assert.True(sensitive);
    }

    [Fact]
    public void IsSensitive_ComplexFieldWithProtectedChild_ReturnsTrue()
    {
        // Arrange
        var field = new ScimAttributeDefinition(
            "credential",
            ScimAttributeType.Complex,
            subAttributes:
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("secret", ScimAttributeType.Text, returned: ScimReturned.Never),
            ]);

        // Act
        var sensitive = ScimSensitiveFields.IsSensitive(field);

        // Assert
        Assert.True(sensitive);
    }

    [Fact]
    public void IsSensitive_ComplexFieldWithPlainChildren_ReturnsFalse()
    {
        // Arrange
        var field = new ScimAttributeDefinition(
            "address",
            ScimAttributeType.Complex,
            subAttributes:
            [
                new ScimAttributeDefinition("street", ScimAttributeType.Text),
                new ScimAttributeDefinition("city", ScimAttributeType.Text),
            ]);

        // Act
        var sensitive = ScimSensitiveFields.IsSensitive(field);

        // Assert
        Assert.False(sensitive);
    }
}
