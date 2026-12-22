using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Search;

namespace Doka.Scim.Protocol.Tests.Search;

public sealed partial class ScimSearchRequestTests
{
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    private static readonly long s_tenOClockUtcTicks = new DateTime(
        2024,
        1,
        1,
        10,
        0,
        0,
        DateTimeKind.Utc).Ticks;

    [Fact]
    public void Parse_SingleQueryParameter_ReturnsThePinnedContinuationFingerprint()
    {
        // Act
        var single = Query(("x", "a"));

        // Assert
        Assert.Equal(
            "DCDE06EC6F2DE7BE13B624DC7BC8539B92E574F96B20FD909167F7E3BB0F5ED9",
            single.ContinuationFingerprint);
    }

    [Fact]
    public void Parse_SecondValueUnderSameNameOrNameDifferingInCase_ReturnsDifferentContinuationFingerprints()
    {
        // Act
        var sameName = Query(("x", "a"), ("x", "b"));
        var distinctNames = Query(("x", "a"), ("X", "b"));

        // Assert
        Assert.NotEqual(sameName.ContinuationFingerprint, distinctNames.ContinuationFingerprint);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Az09-._~")]
    public void Parse_OffsetPreferenceWithValidIgnoredCursor_SelectsOffset(
        string cursor
    )
    {
        // Act
        var request = ParseWithOffsetPreference(cursor);

        // Assert
        Assert.Equal(ScimPaginationMethod.Offset, request.Method);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("Az09-._~/")]
    public void Parse_OffsetPreferenceWithIgnoredCursorOutsideTheAlphabet_ThrowsInvalidCursor(
        string cursor
    )
    {
        // Act
        var error = Record.Exception(() => ParseWithOffsetPreference(cursor));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidCursor", protocolError.ScimType);
        Assert.Equal(400, protocolError.Status);
    }

    [Fact]
    public void Parse_NoParameters_SelectsCursorWithDefaultCount()
    {
        // Act
        var request = Query();

        // Assert
        Assert.Equal(ScimPaginationMethod.Cursor, request.Method);
        Assert.Equal(100, request.Count);
    }

    [Fact]
    public void Parse_NegativeStartIndex_ReturnsStartIndexOne()
    {
        // Act
        var request = Query(("startIndex", "-100"));

        // Assert
        Assert.Equal(1, request.StartIndex);
    }

    [Fact]
    public void Parse_NegativeCountBeyondEveryIntegerRange_ReturnsCountZero()
    {
        // Act
        var request = Query(("count", "-90000000000000000000000"));

        // Assert
        Assert.Equal(0, request.Count);
    }

    [Fact]
    public void Parse_OffsetCountAboveTheMaximum_CapsTheCount()
    {
        // Act
        var request = Query(("startIndex", "1"), ("count", "99999999999999999999"));

        // Assert
        Assert.Equal(1000, request.Count);
    }

    [Fact]
    public void Parse_DefaultCursorCountAboveTheMaximum_CapsTheCount()
    {
        // Act
        var request = Query(("count", "1001"));

        // Assert
        Assert.Equal(ScimPaginationMethod.Cursor, request.Method);
        Assert.False(request.InvalidCount);
        Assert.Equal(1000, request.Count);
    }

    [Fact]
    public void Parse_InitialCursorCountAboveTheMaximum_ThrowsInvalidCount()
    {
        // Act
        var error = Record.Exception(() => Query(("cursor", ""), ("count", "1001")));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidCount", protocolError.ScimType);
    }

    [Fact]
    public void Parse_CursorTogetherWithStartIndex_ThrowsWithoutScimType()
    {
        // Act
        var error = Record.Exception(() => Query(("cursor", ""), ("startIndex", "1")));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(protocolError.ScimType);
    }

    [Fact]
    public void Parse_ExplicitCountEqualToTheDefault_ChangesTheCountBinding()
    {
        // Act
        var withoutCount = Query();
        var withCount = Query(("count", "100"));

        // Assert
        Assert.NotEqual(withoutCount.CountBinding, withCount.CountBinding);
    }

    [Fact]
    public void Parse_ZeroCountAndNegativeCount_ReturnDifferentCountBindings()
    {
        // Act
        var zero = Query(("count", "0"));
        var negative = Query(("count", "-1"));

        // Assert
        Assert.NotEqual(zero.CountBinding, negative.CountBinding);
    }

    [Fact]
    public void Parse_SameTypedCountWithLeadingZeroOrAddedCursor_ReturnsTheSameBindings()
    {
        // Act
        var leadingZero = Query(("count", "01"));
        var withCursor = Query(("count", "1"), ("cursor", "x"));

        // Assert
        Assert.Equal(leadingZero.CountBinding, withCursor.CountBinding);
        Assert.Equal(leadingZero.ContinuationFingerprint, withCursor.ContinuationFingerprint);
    }

    [Fact]
    public void BindUtcInstantComparison_SameInstantWrittenWithOffset_ReturnsZero()
    {
        // Arrange
        var compare = ScimFilterEvaluator.BindUtcInstantComparison(
            JsonSerializer.SerializeToElement("2024-01-01T11:00:00+01:00"));

        // Act
        var order = compare(s_tenOClockUtcTicks);

        // Assert
        Assert.Equal(0, order);
    }

    [Fact]
    public void BindUtcInstantComparison_ValueLaterByAFractionBelowOneTick_ReturnsNegative()
    {
        // Arrange
        var compare = ScimFilterEvaluator.BindUtcInstantComparison(
            JsonSerializer.SerializeToElement("2024-01-01T10:00:00.00000001Z"));

        // Act
        var order = compare(s_tenOClockUtcTicks);

        // Assert
        Assert.True(order < 0);
    }

    [Fact]
    public void BindUtcInstantComparison_ValueWithoutOffset_ReturnsNull()
    {
        // Arrange
        var compare = ScimFilterEvaluator.BindUtcInstantComparison(
            JsonSerializer.SerializeToElement("2024-01-01T10:00:00"));

        // Act
        var order = compare(s_tenOClockUtcTicks);

        // Assert
        Assert.Null(order);
    }

    private static ScimSearchRequest Query(
        params (string Name, string Value)[] pairs
    ) => ScimSearchRequest.Parse(pairs.Select(pair => KeyValuePair.Create(pair.Name, pair.Value)));

    private static ScimSearchRequest ParseWithOffsetPreference(
        string cursor
    ) => ScimSearchRequest.Parse(
        [KeyValuePair.Create("startIndex", "1"), KeyValuePair.Create("cursor", cursor)],
        options: new ScimSearchOptions { MixedMethodPreference = ScimPaginationMethod.Offset });

    private static byte[] ProjectionBody(
        string field,
        string[] paths
    ) => JsonSerializer.SerializeToUtf8Bytes(
        new Dictionary<string, string[]>
        {
            ["schemas"] = [SearchSchema],
            [field] = paths,
        });
}
