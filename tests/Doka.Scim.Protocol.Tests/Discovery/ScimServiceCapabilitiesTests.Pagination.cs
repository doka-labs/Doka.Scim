using Doka.Scim.Protocol.Discovery;

namespace Doka.Scim.Protocol.Tests.Discovery;

public sealed partial class ScimServiceCapabilitiesTests
{
    [Theory]
    [InlineData(true, true, "cursor")]
    [InlineData(true, true, "index")]
    [InlineData(true, false, "cursor")]
    [InlineData(false, true, "index")]
    [InlineData(false, true, null)]
    public void ToDocument_SupportedDefaultPaginationMethod_PublishesItBesideBothMethodFlags(
        bool cursor,
        bool index,
        string? method
    )
    {
        // Arrange
        var config = new ScimServiceCapabilities(
            [s_bearer],
            pagination: new ScimPaginationCapabilities(cursor, index, method, null, null, null));

        // Act
        var pagination = Assert
            .IsType<JsonNode>(
                config
                    .ToDocument(s_location)["pagination"],
                exactMatch: false)
            .AsObject();

        // Assert
        Assert.Equal(
            cursor,
            Assert
                .IsType<JsonNode>(pagination["cursor"], exactMatch: false)
                .GetValue<bool>());

        Assert.Equal(
            index,
            Assert
                .IsType<JsonNode>(pagination["index"], exactMatch: false)
                .GetValue<bool>());

        Assert.Equal(
            method,
            pagination["defaultPaginationMethod"]
                ?.GetValue<string>());
    }

    [Theory]
    [InlineData(true, true, "offset")]
    [InlineData(true, true, "Cursor")]
    [InlineData(true, true, "")]
    [InlineData(false, true, "cursor")]
    [InlineData(true, false, "index")]
    public void Constructor_DefaultPaginationMethodOutsideTheSupportedValues_ThrowsArgumentException(
        bool cursor,
        bool index,
        string method
    )
    {
        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities(
            [s_bearer],
            pagination: new ScimPaginationCapabilities(cursor, index, method, null, null, null)));

        // Assert
        Assert.Equal(
            "pagination",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 1000, 3600)]
    [InlineData(1000, 1000, int.MaxValue)]
    public void ToDocument_PositivePageSizesAndCursorTimeout_PublishesThemUnchanged(
        int defaultPageSize,
        int maxPageSize,
        int cursorTimeout
    )
    {
        // Arrange
        var config = new ScimServiceCapabilities(
            [s_bearer],
            maxPageSize: maxPageSize,
            pagination: new ScimPaginationCapabilities(
                true,
                true,
                "cursor",
                defaultPageSize,
                maxPageSize,
                cursorTimeout));

        // Act
        var pagination = Assert
            .IsType<JsonNode>(
                config
                    .ToDocument(s_location)["pagination"],
                exactMatch: false)
            .AsObject();

        // Assert
        Assert.Equal(
            defaultPageSize,
            Assert
                .IsType<JsonNode>(pagination["defaultPageSize"], exactMatch: false)
                .GetValue<int>());

        Assert.Equal(
            maxPageSize,
            Assert
                .IsType<JsonNode>(pagination["maxPageSize"], exactMatch: false)
                .GetValue<int>());

        Assert.Equal(
            cursorTimeout,
            Assert
                .IsType<JsonNode>(pagination["cursorTimeout"], exactMatch: false)
                .GetValue<int>());
    }

    [Theory]
    [InlineData(0, null, null)]
    [InlineData(-1, null, null)]
    [InlineData(1001, null, null)]
    [InlineData(null, 999, null)]
    [InlineData(null, 1001, null)]
    [InlineData(null, null, 0)]
    [InlineData(null, null, -1)]
    public void Constructor_PageSizeOrCursorTimeoutOutsideTheEffectiveRange_ThrowsArgumentException(
        int? defaultPageSize,
        int? maxPageSize,
        int? cursorTimeout
    )
    {
        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities(
            [s_bearer],
            pagination: new ScimPaginationCapabilities(
                true,
                true,
                "cursor",
                defaultPageSize,
                maxPageSize,
                cursorTimeout)));

        // Assert
        Assert.Equal(
            "pagination",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Constructor_CursorTimeoutWithoutCursorSupport_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities(
            [s_bearer],
            pagination: new ScimPaginationCapabilities(false, true, "index", null, null, 60)));

        // Assert
        Assert.Equal(
            "pagination",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_MaximumPageSizeBelowOne_ThrowsArgumentOutOfRangeException(
        int maxPageSize
    )
    {
        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities([s_bearer], maxPageSize: maxPageSize));

        // Assert
        Assert.Equal(
            "maxPageSize",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }
}
