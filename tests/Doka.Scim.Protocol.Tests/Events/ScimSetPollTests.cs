using System.Text.Json;
using Doka.Scim.Protocol.Events;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimSetPollTests
{
    [Fact]
    public void Read_MixedOutcomes_ComparesExactIdentifiersAndPreservesFirstAcknowledgmentOrder()
    {
        // Arrange
        var bytes = """
            {"ack":["b","a","b"],"setErrs":{"B":{"err":"invalid_request","description":"Invalid event"}}}
            """u8.ToArray();

        // Act
        var poll = ScimSetPoll.Read(bytes);

        // Assert
        Assert.Equal(["b", "a"], poll.Acknowledged);
        Assert.Equal("invalid_request", poll.Errors["B"]);
    }

    [Fact]
    public void Read_ContradictoryOutcomes_RejectsTheEntirePoll()
    {
        // Arrange
        var bytes = """
            {"ack":["a","b"],"setErrs":{"b":{"err":"invalid_request","description":"Invalid event"}}}
            """u8.ToArray();

        // Act
        var error = Record.Exception(() => ScimSetPoll.Read(bytes));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, failure.Status);
    }

    [Theory]
    [InlineData("invalid-key")]
    [InlineData("invalid key")]
    [InlineData("invalid_\u00e9")]
    [InlineData("")]
    public void Read_InvalidErrorCode_RejectsTheWholeAcknowledgment(
        string code
    )
    {
        // Arrange
        var document = new JsonObject
        {
            ["ack"] = new JsonArray("other"),
            ["setErrs"] = new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["err"] = code,
                    ["description"] = "Invalid event",
                },
            },
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(document);

        // Act
        var error = Record.Exception(() => ScimSetPoll.Read(bytes));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, failure.Status);
    }

    [Theory]
    [InlineData("invalid-key")]
    [InlineData("invalid key")]
    [InlineData("invalid_\u00e9")]
    [InlineData("")]
    public void ToDocument_InvalidErrorCode_ThrowsScimProtocolException(
        string code
    )
    {
        // Arrange
        var poll = ScimSetPoll.Read("{}"u8.ToArray());
        var outgoing = poll with { Errors = poll.Errors.Add("event", code) };

        // Act
        var error = Record.Exception(outgoing.ToDocument);

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void ToDocument_ExtensibleErrorCode_RoundTripsWithItsExactCase()
    {
        // Arrange
        var poll = ScimSetPoll.Read(
            """
                {"setErrs":{"event":{"err":"Extension_42","description":"Event rejected"}}}
                """u8.ToArray());

        // Act
        var document = poll.ToDocument();

        // Assert
        Assert.Equal(
            "Extension_42",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(
                            Assert
                                .IsType<JsonNode>(document["setErrs"], exactMatch: false)["event"],
                            exactMatch: false)["err"],
                    exactMatch: false)
                .GetValue<string>());
    }
}
