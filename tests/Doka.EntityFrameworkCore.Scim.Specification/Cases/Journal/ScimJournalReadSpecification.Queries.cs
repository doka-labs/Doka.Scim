namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalReadSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, true)]
    public async Task ReadAsync_FirstHistoryPage_ReadsTheChangeMetadataOnceWithoutPayloadsOrConfirmations(
        int databaseLevel,
        int efLevel,
        bool values,
        bool links
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, values, links);

        // Act
        await history.ReadAsync(0, TestCancellationToken);

        // Assert
        var reads = history.Capture.Reads;
        var metadata = Assert.Single(history.Capture.Naming(history.Quote("ChangedAttributes")));
        Assert.Equal(4, metadata.Rows);
        Assert.DoesNotContain(history.Quote("ReleasedValues"), metadata.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain(history.Quote("MappingLinks"), metadata.Sql, StringComparison.Ordinal);
        Assert.Empty(history.Capture.Naming(history.Quote("WriteConfirmation")));
        Assert.InRange(reads.Count, 1, 3);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_ValuesGranted_ReadsTheTwoReleasedValueRows(
        int databaseLevel,
        int efLevel,
        bool links
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, true, links);

        // Act
        await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.Equal(
            2,
            history
                .Capture
                .Naming(history.Quote("ReleasedValues"))
                .Sum(read => read.Rows));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_ValuesNotGranted_ReadsNoReleasedValues(
        int databaseLevel,
        int efLevel,
        bool links
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, false, links);

        // Act
        await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.Empty(history.Capture.Naming(history.Quote("ReleasedValues")));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_MappingsGranted_ReadsTheThreeMappingLinkRows(
        int databaseLevel,
        int efLevel,
        bool values
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, values, true);

        // Act
        await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.Equal(
            3,
            history
                .Capture
                .Naming(history.Quote("MappingLinks"))
                .Sum(read => read.Rows));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReadAsync_MappingsNotGranted_ReadsNoMappingLinks(
        int databaseLevel,
        int efLevel,
        bool values
    )
    {
        // Arrange
        await using var history = await JournalHistory.StartAsync(Server, databaseLevel, efLevel, values, false);

        // Act
        await history.ReadAsync(0, TestCancellationToken);

        // Assert
        Assert.Empty(history.Capture.Naming(history.Quote("MappingLinks")));
    }
}
