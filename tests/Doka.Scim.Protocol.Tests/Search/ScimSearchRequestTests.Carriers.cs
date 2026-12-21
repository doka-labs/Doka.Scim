using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Search;

namespace Doka.Scim.Protocol.Tests.Search;

public sealed partial class ScimSearchRequestTests
{
    [Fact]
    public void Parse_RepeatedQueryParameterWithoutGrant_ThrowsWithoutScimType()
    {
        // Arrange
        var query = RepeatedCount();

        // Act
        var error = Record.Exception(() => ScimSearchRequest.Parse(query));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(protocolError.ScimType);
    }

    [Fact]
    public void Parse_IdenticalRepeatedQueryParameterWithGrant_ReturnsTheValue()
    {
        // Arrange
        var query = RepeatedCount();
        var options = new ScimSearchOptions { AllowIdenticalDuplicates = true };

        // Act
        var request = ScimSearchRequest.Parse(query, options: options);

        // Assert
        Assert.Equal(1, request.Count);
    }

    [Fact]
    public void Parse_QueryAndBodyCarryTheFieldWithoutBodyPrecedence_ThrowsScimProtocolException()
    {
        // Arrange
        var query = RepeatedCount();
        var options = new ScimSearchOptions { AllowIdenticalDuplicates = true };

        // Act
        var error = Record.Exception(() => ScimSearchRequest.Parse(query, CountTwoBody(), options));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Parse_QueryAndBodyCarryTheFieldWithBodyPrecedenceForIt_ReturnsTheBodyValue()
    {
        // Arrange
        var query = RepeatedCount();
        var options = new ScimSearchOptions
        {
            AllowIdenticalDuplicates = true,
            BodyPrecedenceFields = new HashSet<string> { "count" },
        };

        // Act
        var request = ScimSearchRequest.Parse(query, CountTwoBody(), options);

        // Assert
        Assert.Equal(2, request.Count);
    }

    [Fact]
    public void Parse_RepeatedQueryParameterWithOtherSpellingOfTheValue_ThrowsScimProtocolException()
    {
        // Arrange
        var query = RepeatedCount()
            .Append(KeyValuePair.Create("count", "01"));

        var options = new ScimSearchOptions { AllowIdenticalDuplicates = true };

        // Act
        var error = Record.Exception(() => ScimSearchRequest.Parse(query, options: options));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Theory]
    [InlineData("""{"count":1}""")]
    [InlineData("""{"schemas":[],"count":1}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":"1"}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":1,"COUNT":1}""")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":1.0}""")]
    public void Parse_MalformedBody_ThrowsBadRequest(
        string body
    )
    {
        // Act
        var error = Record.Exception(() => ScimSearchRequest.Parse([], Encoding.UTF8.GetBytes(body)));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, protocolError.Status);
    }

    [Fact]
    public void Parse_OtherBodyCursorWithSameOverriddenUrlCount_ReturnsTheSameContinuationFingerprint()
    {
        // Act
        var first = OverriddenCount(["1"], "")
            .ContinuationFingerprint;

        var next = OverriddenCount(["1"], "next-page")
            .ContinuationFingerprint;

        // Assert
        Assert.Equal(first, next);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("1,1")]
    [InlineData("")]
    public void Parse_OtherOverriddenUrlCounts_ChangesTheContinuationFingerprint(
        string urlCounts
    )
    {
        // Act
        var expected = OverriddenCount(["1"], "")
            .ContinuationFingerprint;

        var other = OverriddenCount(urlCounts.Split(',', StringSplitOptions.RemoveEmptyEntries), "next-page")
            .ContinuationFingerprint;

        // Assert
        Assert.NotEqual(expected, other);
    }

    [Fact]
    public void Parse_CountCarriedByBodyInsteadOfQuery_RecordsTheBodyAsTheCountCarrier()
    {
        // Act
        var fromQuery = Query(("count", "2"));
        var fromBody = OverriddenCount([], "");

        // Assert
        Assert.False(fromQuery.CountFromBody);
        Assert.True(fromBody.CountFromBody);
        Assert.Equal(fromQuery.CountBinding, fromBody.CountBinding);
    }

    private static KeyValuePair<string, string>[] RepeatedCount()
        => [KeyValuePair.Create("count", "1"), KeyValuePair.Create("COUNT", "1")];

    private static byte[] CountTwoBody()

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":2}"""u8.ToArray();

    private static ScimSearchRequest OverriddenCount(
        string[] urlCounts,
        string cursor
    ) => ScimSearchRequest.Parse(
        urlCounts.Select(value => KeyValuePair.Create("count", value)),
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { SearchSchema },
                count = 2,
                cursor,
            }),
        new ScimSearchOptions
        {
            BodyPrecedenceFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "count",
                "cursor",
            },
            AllowIdenticalDuplicates = true,
        });
}
