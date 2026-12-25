using System.IO;
using Doka.Scim.Protocol.Importing;
using Doka.Tabular;
using Doka.Tabular.Csv;
using JetBrains.Annotations;

namespace Doka.EntityFrameworkCore.Scim.Tests.Importing;

public sealed class ScimCsvSourceTests
{
    [Fact]
    public async Task ReadAsync_SelectionThatFails_ListsTheRecordAsUnread()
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
        Assert.Equal([new ScimUnreadRecord(2, ScimUnreadRecord.SelectionFailed)], read.Unread);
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
        Assert.Equal([new ScimUnreadRecord(2, "tabular.conversion.invalidFormat")], read.Unread);
        Assert.Equal([1L, 3L], read.Rows.Select(row => row.Position));
        Assert.Equal(
            "cleo",
            read
                .Rows[1]
                .Fields
                .GetProperty("login")
                .GetString());
    }

    [Fact]
    public async Task ReadAsync_MoreRejectedRecordsThanErrorDetails_ListsEveryPosition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var lines = Enumerable
            .Range(1, 2000)
            .Select(index => index.ToString(CultureInfo.InvariantCulture) + ",user,maybe")
            .ToArray();

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', lines)));

        // Act
        var read = await ScimCsvSource.ReadAsync(
            new CsvFormat(new CsvFormatOptions { Import = new CsvImportOptions { Strategy = ImportStrategy.Partial } }),
            stream,
            Map(),
            Fields,
            cancellationToken);

        // Assert
        Assert.Empty(read.Rows);
        Assert.Equal(
            Enumerable
                .Range(1, 2000)
                .Select(index => (long?)index)
                .ToArray(),
            read
                .Unread
                .Select(record => record.Position)
                .ToArray());

        Assert.DoesNotContain(read.Unread, record => record.Code.Contains("maybe", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReadAsync_FileThatEndsInsideAQuotedField_ListsTheStop()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        using var stream = new MemoryStream("1001,anna,true\n1002,\"ben,true"u8.ToArray());

        // Act
        var read = await ScimCsvSource.ReadAsync(
            new CsvFormat(new CsvFormatOptions { Import = new CsvImportOptions { Strategy = ImportStrategy.Partial } }),
            stream,
            Map(),
            Fields,
            cancellationToken);

        // Assert
        Assert.NotEmpty(read.Unread);
        Assert.DoesNotContain(read.Unread, record => record.Code.Contains("ben", StringComparison.Ordinal));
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
