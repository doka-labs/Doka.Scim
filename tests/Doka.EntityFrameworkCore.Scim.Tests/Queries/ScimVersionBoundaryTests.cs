namespace Doka.EntityFrameworkCore.Scim.Tests.Queries;

public sealed class ScimVersionBoundaryTests
{
    private static readonly string s_tag = ScimResourceVersion.Tag(new string('e', 64), new string('a', 64));
    private static readonly ScimSearchPosition s_sortWeight = new(ScimIdentitySearchKeys.Sort(s_tag), "AB");

    [Fact]
    public void Parse_VersionSeekWithASortWeight_Throws400InvalidCursor()
    {
        // Arrange
        var weight = s_sortWeight;

        // Act
        var failure = Record.Exception(() => ScimSearchBoundary.Parse(weight, ScimSearchField.Typed, true));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidCursor", error.ScimType);
    }

    [Fact]
    public void Parse_VersionSeekWithTheExactCurrentTag_ReturnsTheBoundaryWithTheTag()
    {
        // Arrange
        var current = s_sortWeight with { SortValue = s_tag };

        // Act
        var boundary = ScimSearchBoundary.Parse(current, ScimSearchField.Typed, true);

        // Assert
        Assert.Equal(new ScimSearchBoundary(s_tag, 0, false, "AB"), boundary);
    }

    [Fact]
    public void Parse_SortWeightOutsideAVersionSeek_ReturnsABoundary()
    {
        // Arrange
        var weight = s_sortWeight;

        // Act
        var boundary = ScimSearchBoundary.Parse(weight, ScimSearchField.Typed);

        // Assert
        Assert.NotNull(boundary);
    }
}
