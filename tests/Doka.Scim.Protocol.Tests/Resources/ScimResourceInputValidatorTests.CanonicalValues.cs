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
    [InlineData("HTTP://[2001:DB8::1]:80/A", "http://[2001:db8::1]/A")]
    [InlineData("https://example.com/Profiles/Ada", "https://example.com/Profiles/Ada")]
    public void Parse_ReferenceWithCapitalsInSchemeOrHost_StoresThemInLowerCase(
        string sent,
        string expected
    )
    {
        // Act
        var input = ScimResourceInputValidator.Parse(ProfileUser(sent), ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(expected, ProfileUrl(input));
    }

    [Theory]
    [InlineData("https://example.com/%7eada%2dl/%c3%a4%2f", "https://example.com/~ada-l/%C3%A4%2F")]
    [InlineData("https://example.com/p?q=%7e%2b#%61%2b", "https://example.com/p?q=~%2B#a%2B")]
    [InlineData("https://example.com/a/./b/../c", "https://example.com/a/c")]
    [InlineData("https://example.com/a/%2e%2E/c/.", "https://example.com/c/")]
    [InlineData("https://example.com:443/p", "https://example.com/p")]
    [InlineData("http://example.com:/p", "http://example.com/p")]
    [InlineData("http://example.com:443/p", "http://example.com:443/p")]
    public void Parse_ProfileUrlInAnotherEquivalentSpelling_StoresTheNormalForm(
        string sent,
        string expected
    )
    {
        // Act
        var input = ScimResourceInputValidator.Parse(ProfileUser(sent), ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(expected, ProfileUrl(input));
    }

    [Theory]
    [InlineData("https://example.com/%7eada.png", "https://example.com/~ada.png")]
    [InlineData("https://example.com/a/../b.png", "https://example.com/b.png")]
    [InlineData("https://example.com:443/b.png", "https://example.com/b.png")]
    public void Parse_PhotoInAnotherEquivalentSpelling_StoresTheNormalForm(
        string sent,
        string expected
    )
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada",
             "photos":[{"value":"{{sent}}","type":"photo"}]}
            """);

        // Act
        var input = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            expected,
            input
                .WritableAttributes
                .GetProperty("photos")[0]
                .GetProperty("value")
                .GetString());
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
