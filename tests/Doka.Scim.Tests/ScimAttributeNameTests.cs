namespace Doka.Scim.Tests;

public sealed class ScimAttributeNameTests
{
    [Theory]
    [InlineData("userName")]
    [InlineData("a$b")]
    [InlineData("a-1_b")]
    public void TryResolve_RegisteredNameInOtherCase_ReturnsDeclaredSpelling(
        string name
    )
    {
        // Arrange
        var registry = new ScimAttributeNameRegistry([name]);

        // Act
        var resolved = registry.TryResolve(name.ToUpperInvariant(), out var canonicalName);

        // Assert
        Assert.True(resolved);
        Assert.Equal(name, canonicalName);
    }

    [Theory]
    [MemberData(nameof(InvalidLocalNames))]
    public void IsValid_InvalidLocalName_ReturnsFalse(
        string name
    )
    {
        // Act
        var valid = ScimAttributeName.IsValid(name);

        // Assert
        Assert.False(valid);
    }

    [Theory]
    [MemberData(nameof(InvalidLocalNames))]
    public void Constructor_InvalidLocalName_ThrowsArgumentException(
        string name
    )
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeNameRegistry([name]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void TryResolve_ReferenceMemberOutsideReferenceScope_ReturnsFalse()
    {
        // Arrange
        var ordinary = new ScimAttributeNameRegistry(["value"]);

        // Act
        var resolved = ordinary.TryResolve("$Ref", out _);

        // Assert
        Assert.False(resolved);
    }

    [Fact]
    public void TryResolve_ReferenceMemberInReferenceScope_ReturnsCanonicalSpelling()
    {
        // Arrange
        var reference = new ScimAttributeNameRegistry(["value"], definesReferenceSubAttribute: true);

        // Act
        var resolved = reference.TryResolve("$REF", out var canonicalName);

        // Assert
        Assert.True(resolved);
        Assert.Equal("$ref", canonicalName);
    }

    [Fact]
    public void Constructor_NamesDifferingOnlyInCase_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => new ScimAttributeNameRegistry(["userName", "USERNAME"]));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    public static TheoryData<string> InvalidLocalNames() =>
    [
        "",
        "1user",
        "a.b",
        "a:b",
        "$other",
        "Key",
    ];
}
