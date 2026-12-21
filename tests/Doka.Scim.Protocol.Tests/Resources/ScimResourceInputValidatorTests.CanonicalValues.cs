using System.Text;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    [Theory]
    [InlineData("WORK", "work")]
    [InlineData("Home", "home")]
    [InlineData("work", "work")]
    public void Parse_EmailTypeMatchingACanonicalValueInAnotherCase_StoresTheCanonicalSpelling(
        string sent,
        string expected
    )
    {
        // Act
        var input = ScimResourceInputValidator.Parse(EmailUser(sent), ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(expected, EmailType(input));
    }

    [Fact]
    public void Parse_EmailTypeOutsideTheCanonicalValues_StoresItAsSent()
    {
        // Act
        var input = ScimResourceInputValidator.Parse(EmailUser("Pager"), ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal("Pager", EmailType(input));
    }

    [Fact]
    public void Parse_EmailTypeOnAConnectionThatKeepsValues_StoresItAsSent()
    {
        // Act
        var input = ScimResourceInputValidator.Parse(
            EmailUser("WORK"),
            ScimIdentityResourceTypes.User,
            64,
            null,
            canonicalValues: false);

        // Assert
        Assert.Equal("WORK", EmailType(input));
    }

    [Theory]
    [InlineData("HTTPS://Example.COM/Profiles/Ada", "https://example.com/Profiles/Ada")]
    [InlineData("Https://Ada@Example.Com:8443/P?Q=A#F", "https://Ada@example.com:8443/P?Q=A#F")]
    [InlineData("HTTP://[2001:DB8::1]:80/A", "http://[2001:db8::1]:80/A")]
    [InlineData("https://example.com/Profiles/Ada", "https://example.com/Profiles/Ada")]
    public void Parse_ReferenceWithCapitalsInSchemeOrHost_StoresThemInLowerCaseAndKeepsTheRest(
        string sent,
        string expected
    )
    {
        // Act
        var input = ScimResourceInputValidator.Parse(ProfileUser(sent), ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(expected, ProfileUrl(input));
    }

    [Fact]
    public void Parse_ReferenceOnAConnectionThatKeepsValues_StoresItAsSent()
    {
        // Act
        var input = ScimResourceInputValidator.Parse(
            ProfileUser("HTTPS://Example.COM/Profiles/Ada"),
            ScimIdentityResourceTypes.User,
            64,
            null,
            canonicalValues: false);

        // Assert
        Assert.Equal("HTTPS://Example.COM/Profiles/Ada", ProfileUrl(input));
    }

    private static byte[] EmailUser(
        string type
    ) => Encoding.UTF8.GetBytes(
        $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada",
         "emails":[{"value":"ada@example.com","type":"{{type}}"}]}
        """);

    private static byte[] ProfileUser(
        string url
    ) => Encoding.UTF8.GetBytes(
        $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada","profileUrl":"{{url}}"}
        """);

    private static string? EmailType(
        ScimResourceInput input
    ) => input
        .WritableAttributes
        .GetProperty("emails")[0]
        .GetProperty("type")
        .GetString();

    private static string? ProfileUrl(
        ScimResourceInput input
    ) => input
        .WritableAttributes
        .GetProperty("profileUrl")
        .GetString();
}
