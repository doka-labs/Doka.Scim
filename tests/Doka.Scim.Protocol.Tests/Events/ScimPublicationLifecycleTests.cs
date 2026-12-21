using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimPublicationLifecycleTests
{
    [Theory]
    [InlineData("""{"ACTIVE":false}""", """{"Active":true}""")]
    [InlineData("""{"active":null}""", """{"ACTIVE":true}""")]
    public void ChangedActive_UnambiguousChangeToTrue_ReturnsTrue(
        string before,
        string after
    )
    {
        // Arrange
        var state = State(before, after);

        // Act
        var changed = state.ChangedActive();

        // Assert
        Assert.True(changed);
    }

    [Theory]
    [InlineData("""{"active":true}""", """{"ACTIVE":false}""")]
    [InlineData("""{}""", """{"AcTiVe":false}""")]
    public void ChangedActive_UnambiguousChangeToFalse_ReturnsFalse(
        string before,
        string after
    )
    {
        // Arrange
        var state = State(before, after);

        // Act
        var changed = state.ChangedActive();

        // Assert
        Assert.False(changed);
    }

    [Theory]
    [InlineData("""{"ACTIVE":true}""", """{"active":true}""")]
    [InlineData("""{"active":true}""", """{}""")]
    [InlineData("""{"active":true}""", """{"active":null}""")]
    [InlineData("""{"active":"false"}""", """{"active":true}""")]
    [InlineData("""{"active":false,"ACTIVE":true}""", """{"active":true}""")]
    [InlineData("""{"active":true}""", """{"ACTIVE":true,"active":false}""")]
    public void ChangedActive_NoUnambiguousBooleanChange_ReturnsNull(
        string before,
        string after
    )
    {
        // Arrange
        var state = State(before, after);

        // Act
        var changed = state.ChangedActive();

        // Assert
        Assert.Null(changed);
    }

    private static ScimPublicationState State(
        string before,
        string after
    ) => new(
        new ScimResourceSnapshot(JsonSerializer.Deserialize<JsonElement>(before), 1),
        new ScimResourceSnapshot(JsonSerializer.Deserialize<JsonElement>(after), 2),
        [],
        []);
}
