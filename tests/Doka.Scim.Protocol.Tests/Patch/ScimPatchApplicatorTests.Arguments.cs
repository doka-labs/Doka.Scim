using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    [Fact]
    public void Apply_NoOperations_ThrowsForTheOperations()
    {
        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            JsonElement.Parse(User),
            ScimIdentityResourceTypes.User,
            [],
            new ScimFilterEvaluator()));

        // Assert
        Assert.Equal(
            "operations",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    public void Apply_CurrentResourceIsNoObject_Throws(
        string current
    )
    {
        // Arrange
        const string operation = """{"op":"replace","path":"active","value":false}""";

        // Act
        var error = Record.Exception(() => Apply(current, ScimIdentityResourceTypes.User, operation));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }
}
