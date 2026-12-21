using System.Text.Json;
using Doka.Scim.Protocol.Filters;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed partial class ScimFilterEvaluatorTests
{
    private const string OnlyPrimaryEmail = """{"emails":[{"value":"a.example","primary":true}]}""";

    [Theory]
    [InlineData("emails[primary eq false]")]
    [InlineData("emails.primary eq false")]
    [InlineData("emails[primary ne true]")]
    [InlineData("emails[not (primary eq true)]")]
    [InlineData("emails.primary ne true")]
    public void Bind_FalsePrimaryComparisonOnElementsWithoutTheFlag_Matches(
        string filter
    )
    {
        // Act
        var matched = Evaluate(filter, TwoEmails, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(matched);
    }

    [Theory]
    [InlineData("emails[primary eq false]")]
    [InlineData("emails.primary eq false")]
    [InlineData("emails[primary ne true]")]
    [InlineData("emails[not (primary eq true)]")]
    [InlineData("emails.primary ne true")]
    public void Bind_FalsePrimaryComparisonWhenEveryElementIsPrimary_DoesNotMatch(
        string filter
    )
    {
        // Act
        var matched = Evaluate(filter, OnlyPrimaryEmail, ScimIdentityResourceTypes.User);

        // Assert
        Assert.False(matched);
    }

    [Theory]
    [InlineData("""{"value":"a.example"}""", true)]
    [InlineData("""{"value":"a.example","primary":false}""", true)]
    [InlineData("""{"value":"a.example","primary":true}""", false)]
    public void BindSelector_PrimaryEqualFalse_SelectsEachElementWithoutATrueFlag(
        string element,
        bool selected
    )
    {
        // Arrange
        if (!ScimIdentitySchemas.User.TryGetAttribute("emails", out var emails))
        {
            throw new InvalidOperationException("The user schema declares no emails.");
        }

        var match = new ScimFilterEvaluator().BindSelector(Parse("primary eq false"), emails);
        using var document = JsonDocument.Parse(element);

        // Act
        var matched = match(document.RootElement);

        // Assert
        Assert.Equal(selected, matched);
    }
}
