namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchPrimitiveSelectorTests
{
    [Theory]
    [InlineData("value eq \\\"x\\\"", """["X","y"]""")]
    [InlineData("value co \\\"X\\\"", """["x","y"]""")]
    [InlineData("value sw \\\"x\\\"", """["X","y"]""")]
    [InlineData("value ne \\\"x\\\"", """["x"]""")]
    public void Apply_RemovalFromACaseExactList_ComparesTheCaseOfEachValue(
        string selector,
        string remaining
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"codes[{{selector}}]"}""";

        // Act
        var result = Apply(MixedCase, operation);

        // Assert
        Assert.Equal(
            remaining,
            result
                .Resource
                .GetProperty("codes")
                .GetRawText());
    }

    [Theory]
    [InlineData("value eq \\\"x\\\"", """["y"]""")]
    [InlineData("value co \\\"X\\\"", """["y"]""")]
    [InlineData("value sw \\\"x\\\"", """["y"]""")]
    [InlineData("value ne \\\"x\\\"", """["x","X"]""")]
    public void Apply_RemovalFromACaseInsensitiveList_IgnoresTheCaseOfEachValue(
        string selector,
        string remaining
    )
    {
        // Arrange
        var operation = $$"""{"op":"remove","path":"labels[{{selector}}]"}""";

        // Act
        var result = Apply(MixedCase, operation);

        // Assert
        Assert.Equal(
            remaining,
            result
                .Resource
                .GetProperty("labels")
                .GetRawText());
    }

    [Fact]
    public void Apply_ReplacementInACaseExactListWithTheOtherCase_ChangesTheSelectedValue()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"codes[value eq \"x\"]","value":"X"}""";

        // Act
        var result = Apply(MixedCase, operation);

        // Assert
        Assert.Equal(["X", "X", "y"], Texts(result.Resource, "codes"));
        Assert.True(result.Changed);
    }

    [Fact]
    public void Apply_ReplacementInACaseInsensitiveListWithTheOtherCase_ReportsNoChange()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"labels[value eq \"x\"]","value":"X"}""";

        // Act
        var result = Apply(MixedCase, operation);

        // Assert
        Assert.Equal(["x", "X", "y"], Texts(result.Resource, "labels"));
        Assert.False(result.Changed);
    }
}
