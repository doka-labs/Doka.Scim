namespace Doka.Scim.Tests;

public sealed class ScimReferenceNormalFormTests
{
    [Theory]
    [InlineData("URN:EXAMPLE:A%2cb", "urn:example:A%2Cb")]
    [InlineData("urn:example:%7e%2d", "urn:example:%7E%2D")]
    [InlineData("urn:example:a/../b", "urn:example:a/../b")]
    public void Normalize_Urn_ChangesOnlyTheCaseOfPrefixNamespaceAndEscapes(
        string value,
        string expected
    )
    {
        // Act
        var normalized = ScimReferenceNormalForm.Normalize(value);

        // Assert
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("../Users/%7eada")]
    [InlineData("/Users/1:2")]
    [InlineData("mailto:Ada%2dL@Example.com")]
    [InlineData("ldap://example.com:389/a/../%7e")]
    [InlineData("https://example.com//a/...")]
    [InlineData("https://example.com?q")]
    public void Normalize_ReferenceWithoutAnApplicableRule_StaysUnchanged(
        string value
    )
    {
        // Act
        var normalized = ScimReferenceNormalForm.Normalize(value);

        // Assert
        Assert.Equal(value, normalized);
    }

    [Theory]
    [InlineData("http://example.com/../../a", "http://example.com/a")]
    [InlineData("http://example.com/a/..", "http://example.com/")]
    [InlineData("http://example.com/a/b/.", "http://example.com/a/b/")]
    [InlineData("http://example.com/a//../b", "http://example.com/a/b")]
    public void Normalize_PathWithDotSegments_RemovesThem(
        string value,
        string expected
    )
    {
        // Act
        var normalized = ScimReferenceNormalForm.Normalize(value);

        // Assert
        Assert.Equal(expected, normalized);
    }
}
