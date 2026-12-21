using Doka.Scim.Protocol.Async;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimTransitionEventTests
{
    [Theory]
    [InlineData("urn:ietf:params:scim:event:feed:add")]
    [InlineData("urn:ietf:params:scim:event:feed:remove")]
    [InlineData("urn:ietf:params:scim:event:prov:delete")]
    [InlineData("urn:ietf:params:scim:event:prov:activate")]
    [InlineData("urn:ietf:params:scim:event:prov:deactivate")]
    public void Transition_TransitionEventUri_ReturnsTheEventWithAnEmptyPayload(
        string eventUri
    )
    {
        // Act
        var events = ScimSecurityEvents.Transition(eventUri);

        // Assert
        var item = Assert.Single(events);
        Assert.Equal(eventUri, item.Key);
        Assert.Empty(
            Assert
                .IsType<JsonNode>(item.Value, exactMatch: false)
                .AsObject());
    }

    [Theory]
    [InlineData("feed:add")]
    [InlineData("prov:activate")]
    [InlineData("urn:ietf:params:scim:event:prov:create:notice")]
    [InlineData("urn:ietf:params:scim:event:misc:asyncresp")]
    [InlineData("urn:ietf:params:scim:event:prov:Activate")]
    public void Transition_ShortNameOrOtherEventUri_ThrowsArgumentOutOfRangeException(
        string eventUri
    )
    {
        // Act
        var error = Record.Exception(() => ScimSecurityEvents.Transition(eventUri));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }
}
