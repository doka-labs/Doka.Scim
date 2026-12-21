using System.IO;
using Doka.Tabular;
using Doka.Tabular.Csv;
using JetBrains.Annotations;

namespace Doka.EntityFrameworkCore.Scim.Tests.Importing;

public sealed class ScimCsvSourceTests
{
    [Fact]
    public async Task ReadAsync_SelectionThatFails_CountsTheRecordAsUnread()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        using var stream = new MemoryStream("1001,anna,true\n1002,ben,true"u8.ToArray());

        // Act
        var read = await ScimCsvSource.ReadAsync(
            new CsvFormat(new CsvFormatOptions()),
            stream,
            Map(),
            row => row.Number == "1002"
                ? throw new InvalidOperationException("The host cannot select this row.")
                : Fields(row),
            cancellationToken);

        // Assert
        Assert.Equal(1, read.Unread);
        Assert.Equal([1L], read.Rows.Select(row => row.Position));
    }

    [Fact]
    public async Task ReadAsync_PartialFileWithARejectedRecord_ReturnsTheOtherRecordsWithTheirNumbers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        using var stream = new MemoryStream("1001,anna,true\n1002,ben,maybe\n1003,cleo,false"u8.ToArray());

        // Act
        var read = await ScimCsvSource.ReadAsync(
            new CsvFormat(new CsvFormatOptions { Import = new CsvImportOptions { Strategy = ImportStrategy.Partial } }),
            stream,
            Map(),
            Fields,
            cancellationToken);

        // Assert
        Assert.Equal(1, read.Unread);
        Assert.Equal([1L, 3L], read.Rows.Select(row => row.Position));
        Assert.Equal(
            "cleo",
            read
                .Rows[1]
                .Fields
                .GetProperty("login")
                .GetString());
    }

    private static TabularMap<User> Map() => TabularMap
        .For<User>()
        .Column(row => row.Number, index: 0)
        .Column(row => row.Login, index: 1)
        .Column(row => row.Active, index: 2)
        .Build();

    private static JsonElement Fields(
        User row
    ) => JsonSerializer.SerializeToElement(
        new
        {
            number = row.Number,
            login = row.Login,
            active = row.Active,
        });

    // WHY: The tabular reader creates the rows of the source file through the column map.
    [UsedImplicitly]
    private sealed record User(
        string Number,
        string Login,
        bool Active
    );
}
