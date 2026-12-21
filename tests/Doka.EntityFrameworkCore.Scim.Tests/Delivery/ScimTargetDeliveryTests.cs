namespace Doka.EntityFrameworkCore.Scim.Tests.Delivery;

public sealed class ScimTargetDeliveryTests
{
    private static readonly ScimSchemaDefinition s_custom = new(
        "urn:example:sensitive",
        "Custom",
        [
            new ScimAttributeDefinition(
                "credentials",
                ScimAttributeType.Complex,
                subAttributes:
                [
                    new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    new ScimAttributeDefinition("code", ScimAttributeType.Text, mutability: ScimMutability.WriteOnly),
                ]),
            new ScimAttributeDefinition("hidden", ScimAttributeType.Text, returned: ScimReturned.Never),
            new ScimAttributeDefinition(
                "neverContainer",
                ScimAttributeType.Complex,
                returned: ScimReturned.Never,
                subAttributes: [new ScimAttributeDefinition("text", ScimAttributeType.Text)]),
        ]);

    private static readonly ScimResourceTypeDefinition s_type = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [new ScimSchemaExtension(s_custom, false)]);

    [Fact]
    public void Constructor_ProtectedCredentialPath_ThrowsArgumentException()
    {
        // Arrange
        ScimFilterPath[] paths = [new(null, "password", null)];

        // Act
        var error = Record.Exception(() => new ScimDeliveryProfile(
            "tenant",
            "source",
            "target",
            "mapping",
            1,
            ScimIdentityResourceTypes.User,
            paths));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("credentials", null)]
    [InlineData("credentials", "code")]
    [InlineData("hidden", null)]
    [InlineData("neverContainer", "text")]
    public void Constructor_PathReachingWriteOnlyOrNeverReturnedMetadata_ThrowsArgumentException(
        string parent,
        string? child
    )
    {
        // Arrange
        ScimFilterPath[] paths = [new(s_custom.Id, parent, child)];

        // Act
        var error = Record.Exception(() => new ScimDeliveryProfile(
            "tenant",
            "idp",
            "app",
            "fields",
            1,
            s_type,
            paths));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Project_PermittedLabelBesideAWriteOnlyCode_ReleasesOnlyTheLabel()
    {
        // Arrange
        var permitted = new ScimDeliveryProfile(
            "tenant",
            "idp",
            "app",
            "fields",
            1,
            s_type,
            [new ScimFilterPath(s_custom.Id, "credentials", "label")]);

        var row = JsonSerializer.SerializeToElement(
            new Dictionary<string, object>
            {
                [s_custom.Id] = new
                {
                    credentials = new
                    {
                        label = "public",
                        code = "SECRET",
                    },
                },
            });

        // Act
        var released = permitted
            .Project(row)
            .GetRawText();

        // Assert
        Assert.Contains("public", released, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", released, StringComparison.Ordinal);
    }
}
