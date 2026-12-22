using Doka.Scim.Protocol.Filters;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed class ScimFilterElementComparisonTests
{
    [Fact]
    public void TryParse_ComparisonAfterTheValuePath_ReturnsOneConditionOnTheSameElement()
    {
        // Act
        var parsed = Parse(
            "emails[type eq \"work\" or type eq \"home\"].value eq \"ada@example.org\"",
            true,
            out var filter,
            out var error);

        // Assert
        Assert.True(parsed);
        Assert.Equal(ScimFilterError.None, error);
        var element = Assert.IsType<ScimValuePathFilter>(filter);
        Assert.Equal(new ScimFilterPath(null, "emails", null), element.Path);
        var both = Assert.IsType<ScimLogicalFilter>(element.Predicate);
        Assert.True(both.IsConjunction);
        Assert.False(
            Assert.IsType<ScimLogicalFilter>(both.Left)
                .IsConjunction);

        var comparison = Assert.IsType<ScimAttributeFilter>(both.Right);
        Assert.Equal(new ScimFilterPath(null, "value", null), comparison.Path);
        Assert.Equal(ScimFilterOperator.Equal, comparison.Operation);
        Assert.Equal("ada@example.org", comparison.Literal.GetString());
    }

    [Theory]
    [InlineData("userName eq \"ada\" and emails[type eq \"work\"].value eq \"a\"")]
    [InlineData("not (emails[type eq \"work\"].value eq \"a\") or active eq true")]
    [InlineData("emails[type eq \"work\" and value eq \"a\"]")]
    public void TryParse_ComparisonWithinALargerFilter_Succeeds(
        string text
    )
    {
        // Act
        var parsed = Parse(text, true, out _, out var error);

        // Assert
        Assert.True(parsed);
        Assert.Equal(ScimFilterError.None, error);
    }

    [Theory]
    [InlineData("emails[type eq \"work\"].value ne \"a\"")]
    [InlineData("emails[type eq \"work\"].value co \"a\"")]
    [InlineData("emails[type eq \"work\"].value pr")]
    [InlineData("emails[type eq \"work\"].value")]
    [InlineData("emails[type eq \"work\"].")]
    [InlineData("emails[type eq \"work\"]value eq \"a\"")]
    [InlineData("emails[type eq \"work\"].value.part eq \"a\"")]
    [InlineData("emails[type eq \"work\"].urn:example:value eq \"a\"")]
    [InlineData("emails.sub[type eq \"work\"].value eq \"a\"")]
    public void TryParse_AnotherFormAfterTheValuePath_ReturnsInvalidFilter(
        string text
    )
    {
        // Act
        var parsed = Parse(text, true, out _, out var error);

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.InvalidFilter, error);
    }

    [Fact]
    public void TryParse_ComparisonBeyondTheConditionLimit_ReturnsConditionLimit()
    {
        // Act
        var parsed = ScimFilterParser.TryParse(
            "emails[type eq \"work\"].value eq \"a\"",
            new ScimFilterLimits(maximumConditions: 1),
            true,
            out _,
            out var error);

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.ConditionLimit, error);
    }

    [Fact]
    public void TryParse_ComparisonWithoutTheAgreement_ReturnsInvalidFilter()
    {
        // Act
        var parsed = ScimFilterParser.TryParse(
            "emails[type eq \"work\"].value eq \"a\"",
            out _,
            out var error);

        // Assert
        Assert.False(parsed);
        Assert.Equal(ScimFilterError.InvalidFilter, error);
    }

    private static bool Parse(
        string text,
        bool elementComparison,
        out ScimFilter? filter,
        out ScimFilterError error
    ) => ScimFilterParser.TryParse(text, new ScimFilterLimits(), elementComparison, out filter, out error);
}
