using Doka.AspNetCore.Scim.Conditions;
using Microsoft.Extensions.Primitives;

namespace Doka.AspNetCore.Scim.Tests.Conditions;

public sealed class ScimConditionTests
{
    private const string HttpDate = "Sun, 06 Nov 1994 08:49:37 GMT";

    private static readonly DateTimeOffset s_httpDateInstant = new(
        1994,
        11,
        6,
        8,
        49,
        37,
        TimeSpan.Zero);

    [Theory]
    [InlineData("", null, true, false, false)]
    [InlineData("  , , ", "\"\"", true, false, false)]
    [InlineData("\"\"", "\"\"", true, true, true)]
    [InlineData("\"*\"", "\"other\"", true, false, false)]
    [InlineData("*", null, true, true, true)]
    [InlineData("*", "\"value\"", false, false, false)]
    [InlineData("W/\"value\"", "\"value\"", true, false, true)]
    [InlineData("\"value\"", "W/\"value\"", true, false, true)]
    [InlineData("\"X\"", "\"x\"", true, false, false)]
    [InlineData("\"a,b\", \"z\"", "\"a,b\"", true, true, true)]
    [InlineData("\"\\\"", "\"\\\"", true, true, true)]
    [InlineData("\"a\",, ,\"b\"", "\"b\"", true, true, true)]
    public void ParseHeader_EntityTagList_ComparesOpaqueTagsWithExpectedStrength(
        string input,
        string? current,
        bool exists,
        bool strong,
        bool weak
    )
    {
        // Arrange
        string[] lines = [input];

        // Act
        var condition = ScimEntityTagCondition.ParseHeader(lines);
        var strongMatch = condition.MatchesStrong(exists, current);
        var weakMatch = condition.MatchesWeak(exists, current);

        // Assert
        Assert.Equal(strong, strongMatch);
        Assert.Equal(weak, weakMatch);
    }

    [Theory]
    [InlineData("w/\"a\"")]
    [InlineData("\"a b\"")]
    [InlineData("\"a\t\"")]
    [InlineData("* ,")]
    [InlineData(",*")]
    [InlineData("\"a\",*")]
    [InlineData("*,\"a\"")]
    [InlineData("a")]
    [InlineData("\"a\" \"b\"")]
    [InlineData("W/ \"x\"")]
    [InlineData("\"unclosed")]
    public void ParseHeader_MalformedEntityTag_Throws400WithoutScimType(
        string input
    )
    {
        // Arrange
        string[] lines = [input];

        // Act
        var errorFailure = Record.Exception(() => ScimEntityTagCondition.ParseHeader(lines));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(errorFailure);
        Assert.Equal(400, error.Status);
        Assert.Null(error.ScimType);
    }

    [Fact]
    public void Evaluate_IfMatchHeaderReplacedAfterParse_StillMatchesTagFromParsedLines()
    {
        // Arrange
        var snapshot = ParseIfMatchLinesThenReplaceHeader();

        // Act
        var status = snapshot.Evaluate("PATCH", true, "\"b,c\"", null);

        // Assert
        Assert.Null(status);
    }

    [Fact]
    public void Evaluate_IfMatchHeaderReplacedAfterParse_Returns412ForReplacementTag()
    {
        // Arrange
        var snapshot = ParseIfMatchLinesThenReplaceHeader();

        // Act
        var status = snapshot.Evaluate("PATCH", true, "\"updated\"", null);

        // Assert
        Assert.Equal(412, status);
    }

    [Theory]
    [InlineData("PUT", "\"a,b\"", true)]
    [InlineData("PATCH", "W/\"a,b\"", false)]
    public void ParseBulk_SingleEntityTagOnSupportedMethod_ComparesStrongly(
        string method,
        string value,
        bool match
    )
    {
        // Arrange
        var json = JsonSerializer.SerializeToElement(value);

        // Act
        var matched = Assert
            .IsType<ScimEntityTagCondition>(ScimEntityTagCondition.ParseBulk(method, json), exactMatch: false)
            .MatchesStrong(true, "\"a,b\"");

        // Assert
        Assert.Equal(match, matched);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"*\"")]
    public void ParseBulk_QuotedEmptyOrStarTag_MatchesOnlyThatTag(
        string tag
    )
    {
        // Arrange
        var json = JsonSerializer.SerializeToElement(tag);

        // Act
        var condition = Assert.IsType<ScimEntityTagCondition>(
            ScimEntityTagCondition.ParseBulk("PUT", json),
            exactMatch: false);

        // Assert
        Assert.True(condition.MatchesStrong(true, tag));
        Assert.False(condition.MatchesStrong(true, "\"other\""));
    }

    [Theory]
    [InlineData("DELETE", "*")]
    [InlineData("DELETE", "")]
    [InlineData("PUT", " \"a,b\" ")]
    [InlineData("PUT", "\"a\",\"b\"")]
    [InlineData("POST", "\"a,b\"")]
    public void ParseBulk_TagListWildcardOrUnsupportedMethod_Throws400(
        string method,
        string value
    )
    {
        // Arrange
        var json = JsonSerializer.SerializeToElement(value);

        // Act
        var errorFailure = Record.Exception(() => ScimEntityTagCondition.ParseBulk(method, json));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(errorFailure);
        Assert.Equal(400, error.Status);
    }

    [Fact]
    public void ParseBulk_MissingVersion_ReturnsNoCondition()
    {
        // Arrange
        JsonElement missing = default;

        // Act
        var condition = ScimEntityTagCondition.ParseBulk("POST", missing);

        // Assert
        Assert.Null(condition);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("4")]
    public void ParseBulk_VersionIsNotAString_Throws400(
        string version
    )
    {
        // Arrange
        var json = JsonSerializer.Deserialize<JsonElement>(version);

        // Act
        var errorFailure = Record.Exception(() => ScimEntityTagCondition.ParseBulk("PUT", json));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(errorFailure);
        Assert.Equal(400, error.Status);
    }

    [Theory]
    [InlineData("GET", "If-Modified-Since", 0, 304)]
    [InlineData("HEAD", "If-Modified-Since", -1, 304)]
    [InlineData("PATCH", "If-Unmodified-Since", 1, 412)]
    public void Evaluate_DateConditionFailsAtSecondPrecision_PreventsExecution(
        string method,
        string header,
        int skew,
        int expected
    )
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(new HeaderDictionary { [header] = HttpDate }, TimeProvider.System);
        var lastModified = s_httpDateInstant
            .AddSeconds(skew)
            .AddMilliseconds(990);

        // Act
        var status = guard.Evaluate(method, true, null, lastModified);

        // Assert
        Assert.Equal(expected, status);
    }

    [Theory]
    [InlineData("GET", "If-Modified-Since", 1)]
    [InlineData("get", "If-Modified-Since", 0)]
    [InlineData("PUT", "If-Modified-Since", 0)]
    [InlineData("PATCH", "If-Unmodified-Since", 0)]
    public void Evaluate_DateConditionHoldsOrDoesNotApplyToMethod_AllowsExecution(
        string method,
        string header,
        int skew
    )
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(new HeaderDictionary { [header] = HttpDate }, TimeProvider.System);
        var lastModified = s_httpDateInstant
            .AddSeconds(skew)
            .AddMilliseconds(990);

        // Act
        var status = guard.Evaluate(method, true, null, lastModified);

        // Assert
        Assert.Null(status);
    }

    [Theory]
    [InlineData("GET", "If-Modified-Since")]
    [InlineData("HEAD", "If-Modified-Since")]
    [InlineData("get", "If-Modified-Since")]
    [InlineData("PUT", "If-Modified-Since")]
    [InlineData("PATCH", "If-Unmodified-Since")]
    public void Evaluate_DateConditionWithoutLastModified_AllowsExecution(
        string method,
        string header
    )
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(new HeaderDictionary { [header] = HttpDate }, TimeProvider.System);

        // Act
        var status = guard.Evaluate(method, true, null, null);

        // Assert
        Assert.Null(status);
    }

    [Theory]
    [InlineData("Sunday, 06-Nov-94 08:49:37 GMT")]
    [InlineData("Sun Nov  6 08:49:37 1994")]
    [InlineData("Sun, 06 Nov 1994 08:49:37 GMT")]
    public void Evaluate_IfModifiedSinceInHttpDateGrammar_Returns304(
        string date
    )
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(
            new HeaderDictionary { ["If-Modified-Since"] = date },
            TimeProvider.System);

        // Act
        var status = guard.Evaluate("GET", true, null, s_httpDateInstant);

        // Assert
        Assert.Equal(304, status);
    }

    // WHY: A two-digit year more than 50 years ahead means the past century. An unchanged resource answers 304 only to
    // a date after its last change. https://www.rfc-editor.org/rfc/rfc9110#section-5.6.7
    [Theory]
    [InlineData("Wednesday, 01-Jan-76 00:00:00 GMT", 304)]
    [InlineData("Saturday, 01-Jan-77 00:00:00 GMT", null)]
    public void Evaluate_TwoDigitYearAroundFiftyYearsAhead_ReadsOnlyALaterOneAsThePast(
        string date,
        int? expected
    )
    {
        // Arrange
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var guard = ScimRequestConditions.Parse(
            new HeaderDictionary { ["If-Modified-Since"] = date },
            new FixedTime(now));

        // Act
        var status = guard.Evaluate("GET", true, null, now);

        // Assert
        Assert.Equal(expected, status);
    }

    [Theory]
    [InlineData("sun, 06 Nov 1994 08:49:37 GMT")]
    [InlineData("Sun, 06 Nov 1994 08:49:37 gmt")]
    [InlineData("1994-11-06T08:49:37Z")]
    [InlineData("Sun, 06 Nov 1994 08:49:37 GMT, Sun, 06 Nov 1994 08:49:37 GMT")]
    public void Evaluate_IfModifiedSinceOutsideHttpDateGrammar_IgnoresCondition(
        string date
    )
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(
            new HeaderDictionary { ["If-Modified-Since"] = date },
            TimeProvider.System);

        // Act
        var status = guard.Evaluate("GET", true, null, s_httpDateInstant);

        // Assert
        Assert.Null(status);
    }

    [Fact]
    public void Evaluate_MatchingIfMatchAndIfNoneMatchPresent_IgnoresFailingDateConditions()
    {
        // Arrange
        var headers = new HeaderDictionary
        {
            ["If-Modified-Since"] = "Sun, 06 Nov 2094 08:49:37 GMT",
            ["If-Unmodified-Since"] = HttpDate,
            ["If-Match"] = "\"one\"",
            ["If-None-Match"] = "\"two\"",
        };

        // Act
        var status = ScimRequestConditions
            .Parse(headers, TimeProvider.System)
            .Evaluate("GET", true, "\"one\"", LastModifiedBetweenDateConditions());

        // Assert
        Assert.Null(status);
    }

    [Fact]
    public void Evaluate_IfUnmodifiedSinceSentAsList_IgnoresFailingDateCondition()
    {
        // Arrange
        var headers = new HeaderDictionary
        {
            ["If-Modified-Since"] = "Sun, 06 Nov 2094 08:49:37 GMT",
            ["If-Unmodified-Since"] = new StringValues([HttpDate, HttpDate]),
            ["If-None-Match"] = "\"two\"",
        };

        // Act
        var status = ScimRequestConditions
            .Parse(headers, TimeProvider.System)
            .Evaluate("GET", true, "\"one\"", LastModifiedBetweenDateConditions());

        // Assert
        Assert.Null(status);
    }

    [Theory]
    [InlineData("GET", 304)]
    [InlineData("HEAD", 304)]
    [InlineData("Head", 412)]
    [InlineData("PATCH", 412)]
    [InlineData("DELETE", 412)]
    public void Evaluate_MatchingIfNoneMatch_PreventsExecution(
        string method,
        int expected
    )
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(
            new HeaderDictionary { ["If-None-Match"] = "W/\"one\"" },
            TimeProvider.System);

        // Act
        var status = guard.Evaluate(method, true, "\"one\"", null);

        // Assert
        Assert.Equal(expected, status);
    }

    [Fact]
    public void Evaluate_NoConditionAndNoHostRequirement_AllowsExecution()
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(new HeaderDictionary(), TimeProvider.System);

        // Act
        var status = guard.Evaluate("PUT", true, "\"one\"", null);

        // Assert
        Assert.Null(status);
    }

    [Fact]
    public void Evaluate_NoConditionButHostRequiresOne_Returns428()
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(new HeaderDictionary(), TimeProvider.System);

        // Act
        var status = guard.Evaluate("PUT", true, "\"one\"", null, true);

        // Assert
        Assert.Equal(428, status);
    }

    [Fact]
    public void Evaluate_WeakIfMatchUnderHostRequirement_Returns412()
    {
        // Arrange
        var guard = ScimRequestConditions.Parse(
            new HeaderDictionary { ["If-Match"] = "W/\"one\"" },
            TimeProvider.System);

        // Act
        var status = guard.Evaluate("PUT", true, "\"one\"", null, true);

        // Assert
        Assert.Equal(412, status);
    }

    [Fact]
    public void Parse_MalformedIfMatch_Throws400()
    {
        // Arrange
        var headers = new HeaderDictionary { ["If-Match"] = "one" };

        // Act
        var failure = Record.Exception(() => ScimRequestConditions.Parse(headers, TimeProvider.System));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    private static ScimHttpPreconditions ParseIfMatchLinesThenReplaceHeader()
    {
        // WHY: StringValues has neither an Add method nor a collection builder, so the suggested collection
        // expression does not compile.
        // ReSharper disable once UseCollectionExpression
        var headers = new HeaderDictionary { ["If-Match"] = new StringValues(["W/\"a\"", "\"b,c\"", ","]) };
        var snapshot = ScimRequestConditions.Parse(headers, TimeProvider.System);
        headers["If-Match"] = "\"updated\"";

        return snapshot;
    }

    private static DateTimeOffset LastModifiedBetweenDateConditions() => new(
        2020,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    private sealed class FixedTime : TimeProvider
    {
        private readonly DateTimeOffset _now;

        internal FixedTime(
            DateTimeOffset now
        )
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
