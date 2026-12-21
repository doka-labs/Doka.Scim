using Doka.Scim.Protocol.Filters;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed class ScimPasswordCandidatesTests
{
    [Theory]
    [InlineData("PASSWORD eq \"s\"", 1)]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User:password eq \"s\"", 1)]
    [InlineData("not (password eq \"s\" and (password eq \"s\" or password eq \"t\"))", 3)]
    public void Count_CorePasswordStringEqualityOnUser_ReturnsTheNumberOfComparisons(
        string text,
        int expected
    )
    {
        // Arrange
        var filter = Parse(text);

        // Act
        var count = ScimPasswordCandidates.Count(filter, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(expected, count);
    }

    [Theory]
    [InlineData("urn:sample:custom:password eq \"s\"")]
    [InlineData("emails[password eq \"s\"]")]
    [InlineData("password ne \"s\"")]
    [InlineData("password eq null")]
    [InlineData("password eq true")]
    [InlineData("password pr")]
    public void Count_NoCorePasswordStringEqualityOnUser_ReturnsZero(
        string text
    )
    {
        // Arrange
        var filter = Parse(text);

        // Act
        var count = ScimPasswordCandidates.Count(filter, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(0, count);
    }

    [Theory]
    [InlineData("PASSWORD eq \"s\"")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User:password eq \"s\"")]
    [InlineData("not (password eq \"s\" and (password eq \"s\" or password eq \"t\"))")]
    [InlineData("urn:sample:custom:password eq \"s\"")]
    [InlineData("emails[password eq \"s\"]")]
    [InlineData("password ne \"s\"")]
    [InlineData("password eq null")]
    [InlineData("password eq true")]
    [InlineData("password pr")]
    public void Count_PasswordFilterOnGroup_ReturnsZero(
        string text
    )
    {
        // Arrange
        var filter = Parse(text);

        // Act
        var count = ScimPasswordCandidates.Count(filter, ScimIdentityResourceTypes.Group);

        // Assert
        Assert.Equal(0, count);
    }

    private static ScimFilter Parse(
        string text
    ) => ScimFilterParser.TryParse(text, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The filter of the case does not parse.");
}
