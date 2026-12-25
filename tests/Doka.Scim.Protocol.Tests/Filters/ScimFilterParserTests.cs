using System.Text.Json;
using Doka.Scim.Protocol.Filters;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed class ScimFilterParserTests
{
    private const string NamePrefix = "name eq \"";

    private static readonly string s_nestingAtTheDepthLimit =
        string.Concat(Enumerable.Repeat("(", 32)) + "a pr" + new string(')', 32);

    private static readonly string s_conditionsAtTheLimit = string.Join(
        " or ",
        Enumerable.Repeat("x eq \"[not (a pr)]\"", 100));

    private static readonly string s_textAtTheDefaultByteLimit =
        NamePrefix + new string('a', 65536 - NamePrefix.Length - 1) + "\"";

    [Fact]
    public void TryParse_PresenceOperator_ReturnsFilterWithoutLiteral()
    {
        // Act
        var parsed = ScimFilterParser.TryParse("urn:example:schema:custom.a$b pr", out var filter, out var error);

        // Assert
        Assert.True(parsed);
        var atom = Assert.IsType<ScimAttributeFilter>(filter);
        Assert.Equal(ScimFilterError.None, error);
        Assert.Equal(new ScimFilterPath("urn:example:schema", "custom", "a$b"), atom.Path);
        Assert.Equal(ScimFilterOperator.Present, atom.Operation);
        Assert.Equal(JsonValueKind.Undefined, atom.Literal.ValueKind);
    }

    [Theory]
    [InlineData("a$b eq \"x\"", "a$b", null)]
    [InlineData("contact$Kind.a$b eq \"x\"", "contact$Kind", "a$b")]
    public void TryParse_ShortPathWithAnInnerDollar_ReturnsThePath(
        string text,
        string attribute,
        string? subAttribute
    )
    {
        // Act
        var parsed = ScimFilterParser.TryParse(text, out var filter, out var error);

        // Assert
        Assert.True(parsed);
        Assert.Equal(ScimFilterError.None, error);
        Assert.Equal(
            new ScimFilterPath(null, attribute, subAttribute),
            Assert.IsType<ScimAttributeFilter>(filter)
                .Path);
    }

    [Theory]
    [InlineData("(meta.resourceType eq User) or (meta.resourceType eq Group)")]
    [InlineData("displayName sw 'Group'")]
    public void TryParse_ComparisonValueThatIsNoJsonLiteral_Fails(
        string text
    )
    {
        // Act
        var parsed = ScimFilterParser.TryParse(text, out _, out var error);

        // Assert
        Assert.False(parsed);
        Assert.NotEqual(ScimFilterError.None, error);
    }

    [Theory]
    [InlineData("eQ null", ScimFilterOperator.Equal)]
    [InlineData("nE \"a\"", ScimFilterOperator.NotEqual)]
    [InlineData("co \"...\"", ScimFilterOperator.Contains)]
    [InlineData("sW \"a\"", ScimFilterOperator.StartsWith)]
    [InlineData("ew \"B\"", ScimFilterOperator.EndsWith)]
    [InlineData("gt 12500000000000000000000000000000", ScimFilterOperator.GreaterThan)]
    [InlineData("ge 0.125e-8", ScimFilterOperator.GreaterThanOrEqual)]
    [InlineData("eq -0.0100E+007", ScimFilterOperator.Equal)]
    [InlineData("LT -1", ScimFilterOperator.LessThan)]
    [InlineData("le false", ScimFilterOperator.LessThanOrEqual)]
    public void TryParse_ComparisonOperator_ReturnsFilterWithTheUnroundedLiteralText(
        string expression,
        ScimFilterOperator expected
    )
    {
        // Act
        var parsed = ScimFilterParser.TryParse(
            "urn:example:schema:custom.a$b " + expression,
            out var filter,
            out var error);

        // Assert
        Assert.True(parsed);
        var atom = Assert.IsType<ScimAttributeFilter>(filter);
        Assert.Equal(ScimFilterError.None, error);
        Assert.Equal(new ScimFilterPath("urn:example:schema", "custom", "a$b"), atom.Path);
        Assert.Equal(expected, atom.Operation);
        Assert.Equal(expression[3..], atom.Literal.GetRawText());
    }

    [Fact]
    public void TryParse_MixedLogicalOperators_BindsNotBeforeAndBeforeOr()
    {
        // Act
        var parsed = ScimFilterParser.TryParse("a pr or not (b eq true) and (c pr or d pr)", out var tree, out _);

        // Assert
        Assert.True(parsed);
        var root = Assert.IsType<ScimLogicalFilter>(tree);
        Assert.False(root.IsConjunction);
        var and = Assert.IsType<ScimLogicalFilter>(root.Right);
        Assert.True(and.IsConjunction);
        Assert.IsType<ScimNegatedFilter>(and.Left);
        Assert.False(
            Assert.IsType<ScimLogicalFilter>(and.Right)
                .IsConjunction);
    }

    [Theory]
    [InlineData("a eq \"not (x)\"")]
    [InlineData("a eq \"not(b pr)\"")]
    [InlineData("a co \") or (\"")]
    [InlineData("a sw \"x and not (y pr)\"")]
    [InlineData("a ew \"b[c pr]\"")]
    [InlineData("a eq \"\\\" or not (b pr) or c eq \\\"\"")]
    public void TryParse_OperatorTextInsideAStringLiteral_ReturnsOneComparisonWithTheWholeLiteral(
        string expression
    )
    {
        // Act
        var parsed = ScimFilterParser.TryParse(expression, out var filter, out var error);

        // Assert
        Assert.True(parsed);
        var atom = Assert.IsType<ScimAttributeFilter>(filter);
        Assert.Equal(ScimFilterError.None, error);
        Assert.Equal(expression[5..], atom.Literal.GetRawText());
    }

    [Theory]
    [InlineData("not(a pr)")]
    [InlineData("NOT (a pr)")]
    [InlineData("not pr")]
    [InlineData("emails[type eq \"work\" and (value co \"@\u00e4\" or primary eq true)]")]
    [InlineData("x[y[z eq \"v\"] and a eq \"b\"]")]
    [InlineData("http://[::1]/names(0):k pr")]
    [InlineData("members.$REF pr")]
    [InlineData("unregisteredAttribute pr")]
    public void TryParse_GrammaticalFilterBeforeSchemaBinding_ReturnsTrue(
        string input
    )
    {
        // Act
        var parsed = ScimFilterParser.TryParse(input, out _, out _);

        // Assert
        Assert.True(parsed);
    }

    [Theory]
    [InlineData("x[y[z eq \"v\"]]")]
    [InlineData("not  (a pr)")]
    [InlineData("not a pr")]
    [InlineData("x pr ")]
    [InlineData(" x pr")]
    [InlineData("x\tpr")]
    [InlineData("x eq  TRUE")]
    [InlineData("x eq TRUE")]
    [InlineData("x eq [1]")]
    [InlineData("x eq {}")]
    [InlineData("x eq 01")]
    [InlineData("x eq +1")]
    [InlineData("x eq -00.1")]
    [InlineData("x eq 1e+")]
    [InlineData("x eq .5")]
    [InlineData("x eq 2.")]
    [InlineData("x eq 1\t")]
    [InlineData("x eq \"\\uD800\"")]
    [InlineData("x eq \"\\u000g\"")]
    [InlineData("x \u017fw \"a\"")]
    [InlineData("x regex \"q\"")]
    [InlineData("x.y.z pr")]
    [InlineData("x pr and ")]
    [InlineData("a[]")]
    [InlineData("()")]
    [InlineData("x$[a pr")]
    [InlineData("$other pr")]
    public void TryParse_MalformedSyntax_ReturnsInvalidFilterWithoutFilter(
        string input
    )
    {
        // Act
        var parsed = ScimFilterParser.TryParse(input, out var filter, out var error);

        // Assert
        Assert.False(parsed);
        Assert.Null(filter);
        Assert.Equal(ScimFilterError.InvalidFilter, error);
    }

    [Fact]
    public void TryParse_NestingAtTheDepthLimit_ReturnsTrue()
    {
        // Act
        var parsed = ScimFilterParser.TryParse(s_nestingAtTheDepthLimit, out _, out _);

        // Assert
        Assert.True(parsed);
    }

    [Fact]
    public void TryParse_NestingBeyondTheDepthLimit_ReturnsDepthLimit()
    {
        // Act
        var parsed = ScimFilterParser.TryParse("not(" + s_nestingAtTheDepthLimit + ")", out _, out var depthError);

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.DepthLimit, depthError);
    }

    [Fact]
    public void TryParse_ConditionsAtTheConditionLimit_ReturnsTrue()
    {
        // Act
        var parsed = ScimFilterParser.TryParse("v[" + s_conditionsAtTheLimit + "]", out _, out _);

        // Assert
        Assert.True(parsed);
    }

    [Fact]
    public void TryParse_ConditionsBeyondTheConditionLimit_ReturnsConditionLimit()
    {
        // Act
        var parsed = ScimFilterParser.TryParse("x pr and v[" + s_conditionsAtTheLimit + "]", out _, out var countError);

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.ConditionLimit, countError);
    }

    [Fact]
    public void TryParse_TextAtTheConfiguredByteLimit_ReturnsTrue()
    {
        // Arrange
        var bytes = new ScimFilterLimits(maximumUtf8Bytes: 9);

        // Act
        var parsed = ScimFilterParser.TryParse("a eq \"\u00E9\"", out _, out _, bytes);

        // Assert
        Assert.True(parsed);
    }

    [Fact]
    public void TryParse_TextBeyondTheConfiguredByteLimit_ReturnsTextLimit()
    {
        // Arrange
        var bytes = new ScimFilterLimits(maximumUtf8Bytes: 9);

        // Act
        var parsed = ScimFilterParser.TryParse("a eq \"\u00E9x\"", out _, out var textError, bytes);

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.TextLimit, textError);
    }

    [Fact]
    public void TryParse_TextAtTheDefaultByteLimit_ReturnsTrue()
    {
        // Act
        var parsed = ScimFilterParser.TryParse(s_textAtTheDefaultByteLimit, out _, out _);

        // Assert
        Assert.True(parsed);
    }

    [Fact]
    public void TryParse_TextOneByteBeyondTheDefaultLimit_ReturnsTextLimit()
    {
        // Arrange
        var text = s_textAtTheDefaultByteLimit.Insert(NamePrefix.Length, "a");

        // Act
        var parsed = ScimFilterParser.TryParse(text, out _, out var over);

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.TextLimit, over);
    }

    [Fact]
    public void TryParse_EscapeLongerThanTheByteLimitBeforeDecoding_ReturnsTextLimit()
    {
        // Arrange
        const string literalWithEscape = "k eq \"\\u0041\"";

        // Act
        var parsed = ScimFilterParser.TryParse(
            literalWithEscape,
            out _,
            out var escaped,
            new ScimFilterLimits(maximumUtf8Bytes: 8));

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.TextLimit, escaped);
    }

    [Fact]
    public void CheckTextBudget_UnpairedSurrogate_ReturnsInvalidFilter()
    {
        // Act
        var error = ScimFilterParser.CheckTextBudget("k eq \"" + (char)0xd800 + "\"", new ScimFilterLimits());

        // Assert
        Assert.Equal(ScimFilterError.InvalidFilter, error);
    }

    [Fact]
    public void TryParse_NestingOfSixteenThousandUnderAHostLimit_ReturnsTheInnermostFilter()
    {
        // Arrange
        var limits = new ScimFilterLimits(maximumDepth: 16000);
        var filter = new string('(', 16000) + "a pr" + new string(')', 16000);

        // Act
        var succeeded = ScimFilterParser.TryParse(filter, out var parsed, out _, limits);

        // Assert
        Assert.True(succeeded);
        Assert.IsType<ScimAttributeFilter>(parsed);
    }

    [Theory]
    [InlineData(0, 1, 1, "maximumDepth")]
    [InlineData(-1, 1, 1, "maximumDepth")]
    [InlineData(1, 0, 1, "maximumConditions")]
    [InlineData(1, -1, 1, "maximumConditions")]
    [InlineData(1, 1, 0, "maximumUtf8Bytes")]
    [InlineData(1, 1, -1, "maximumUtf8Bytes")]
    public void ScimFilterLimits_LimitBelowOne_Throws(
        int depth,
        int conditions,
        int bytes,
        string parameter
    )
    {
        // Act
        var error = Record.Exception(() => new ScimFilterLimits(depth, conditions, bytes));

        // Assert
        Assert.Equal(
            parameter,
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }
}
