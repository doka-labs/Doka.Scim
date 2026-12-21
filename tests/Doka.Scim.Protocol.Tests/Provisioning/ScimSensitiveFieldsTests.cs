using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Provisioning;

public sealed class ScimSensitiveFieldsTests
{
    [Fact]
    public void IsSensitive_PlainField_ReturnsFalse()
    {
        var field = new ScimAttributeDefinition("nickName", ScimAttributeType.Text);

        Assert.False(ScimSensitiveFields.IsSensitive(field));
    }

    [Fact]
    public void IsSensitive_ProtectedField_ReturnsTrue()
    {
        var field = new ScimAttributeDefinition("token", ScimAttributeType.Text, requiresProtectedStorage: true);

        Assert.True(ScimSensitiveFields.IsSensitive(field));
    }

    [Fact]
    public void IsSensitive_WriteOnlyField_ReturnsTrue()
    {
        var field = new ScimAttributeDefinition(
            "password",
            ScimAttributeType.Text,
            mutability: ScimMutability.WriteOnly);

        Assert.True(ScimSensitiveFields.IsSensitive(field));
    }

    [Fact]
    public void IsSensitive_ComplexFieldWithProtectedChild_ReturnsTrue()
    {
        var field = new ScimAttributeDefinition(
            "credential",
            ScimAttributeType.Complex,
            subAttributes:
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("secret", ScimAttributeType.Text, returned: ScimReturned.Never),
            ]);

        Assert.True(ScimSensitiveFields.IsSensitive(field));
    }

    [Fact]
    public void IsSensitive_ComplexFieldWithPlainChildren_ReturnsFalse()
    {
        var field = new ScimAttributeDefinition(
            "address",
            ScimAttributeType.Complex,
            subAttributes:
            [
                new ScimAttributeDefinition("street", ScimAttributeType.Text),
                new ScimAttributeDefinition("city", ScimAttributeType.Text),
            ]);

        Assert.False(ScimSensitiveFields.IsSensitive(field));
    }
}
