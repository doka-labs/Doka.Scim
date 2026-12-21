using Doka.Scim.Protocol.Filters;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed class ScimFilterBinderTests
{
    [Theory]
    [InlineData("value pr", ScimAttributeType.Boolean)]
    [InlineData("vAlUe eq false", ScimAttributeType.Boolean)]
    [InlineData("value ne null", ScimAttributeType.DateTime)]
    [InlineData("value gt 5", ScimAttributeType.WholeNumber)]
    [InlineData("value ge 5.0", ScimAttributeType.FractionalNumber)]
    [InlineData("value co \"AQ\"", ScimAttributeType.Binary)]
    [InlineData("value sw \"\"", ScimAttributeType.Text)]
    public void ValidateSelector_PrimitiveElementPredicate_AcceptsThePredicate(
        string text,
        ScimAttributeType type
    )
    {
        // Arrange
        var predicate = Parse(text);
        var target = new ScimAttributeDefinition("flags", type, multiValued: true);

        // Act
        var error = Record.Exception(() => ScimFilterBinder.ValidateSelector(predicate, target));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("value pr", ScimAttributeType.Boolean)]
    [InlineData("vAlUe eq false", ScimAttributeType.Boolean)]
    [InlineData("value ne null", ScimAttributeType.DateTime)]
    [InlineData("value gt 5", ScimAttributeType.WholeNumber)]
    [InlineData("value ge 5.0", ScimAttributeType.FractionalNumber)]
    [InlineData("value co \"AQ\"", ScimAttributeType.Binary)]
    [InlineData("value sw \"\"", ScimAttributeType.Text)]
    public void ValidateSelector_PrimitiveElementPredicateOnASingleValuedAttribute_ThrowsInvalidPath(
        string text,
        ScimAttributeType type
    )
    {
        // Arrange
        var predicate = Parse(text);
        var target = new ScimAttributeDefinition("flag", type);

        // Act
        var error = Record.Exception(() => ScimFilterBinder.ValidateSelector(predicate, target));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidPath", rejection.ScimType);
    }

    [Theory]
    [InlineData("value gt false", ScimAttributeType.Boolean)]
    [InlineData("value lt \"AQ==\"", ScimAttributeType.Binary)]
    [InlineData("value co null", ScimAttributeType.Text)]
    [InlineData("other pr", ScimAttributeType.Text)]
    [InlineData("urn:example:schema:value pr", ScimAttributeType.Text)]
    [InlineData("value.foo pr", ScimAttributeType.Text)]
    [InlineData("value pr or value eq \"0\"", ScimAttributeType.WholeNumber)]
    [InlineData("value ne 3.2", ScimAttributeType.WholeNumber)]
    [InlineData("value eq \"2015-02-31T12:00:00Z\"", ScimAttributeType.DateTime)]
    [InlineData("value ew \"!\"", ScimAttributeType.Binary)]
    public void ValidateSelector_BranchInvalidForTheElementType_ThrowsInvalidFilter(
        string text,
        ScimAttributeType type
    )
    {
        // Arrange
        var predicate = Parse(text);
        var target = new ScimAttributeDefinition("values", type, multiValued: true);

        // Act
        var error = Record.Exception(() => ScimFilterBinder.ValidateSelector(predicate, target));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidFilter", protocolError.ScimType);
        Assert.Equal(400, protocolError.Status);
    }

    [Fact]
    public void ValidateSelector_PredicateOverSubAttributesOfTheComplexAttribute_AcceptsThePredicate()
    {
        // Arrange
        var emails = Emails();
        var valid = Parse("TYPE eq \"work\" and (PRIMARY eq false or value co \"@\")");

        // Act
        var error = Record.Exception(() => ScimFilterBinder.ValidateSelector(valid, emails));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void ValidateSelector_PredicateReadingAnotherResourceField_ThrowsScimProtocolException()
    {
        // Arrange
        var emails = Emails();
        var invalid = Parse("type pr or userName pr");

        // Act
        var error = Record.Exception(() => ScimFilterBinder.ValidateSelector(invalid, emails));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    private static ScimFilter Parse(
        string text
    ) => ScimFilterParser.TryParse(text, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The filter of the case does not parse.");

    private static ScimAttributeDefinition Emails()
        => ScimIdentitySchemas.User.TryGetAttribute("emails", out var emails)
            ? emails
            : throw new InvalidOperationException("The User schema does not declare emails.");
}
