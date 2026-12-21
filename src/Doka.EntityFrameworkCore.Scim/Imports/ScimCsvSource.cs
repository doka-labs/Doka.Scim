namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reads the typed Doka.Tabular CSV rows of a source file into records for a source sync.</summary>
/// <remarks>
///     A record the parser does not hand over, or whose selection fails, is counted as unread; its key is unknown, so
///     a complete sync withholds the removals of its kind. Under the strict strategy of Doka.Tabular one rejected
///     record leaves every record unread.
/// </remarks>
[PublicAPI]
public static class ScimCsvSource
{
    // WHY: Unset call settings take the settings of the format, so the host's format decides the error strategy.
    private static readonly CsvImportOptions s_options = new();

    private static readonly TabularBatchOptions s_batch = new()
    {
        BatchSize = 256,
    };

    /// <summary>Reads every record of the file and selects its field object.</summary>
    /// <param name="csv">The CSV format of the file.</param>
    /// <param name="source">The file.</param>
    /// <param name="map">The Tabular map of the typed row.</param>
    /// <param name="select">Builds the field object of a typed row; the result must be a JSON object.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    [RequiresDynamicCode("Doka.Tabular compiles mapped accessors at runtime.")]
    [RequiresUnreferencedCode("Doka.Tabular binds explicitly mapped CLR properties by reflection.")]
    public static async Task<ScimCsvSourceRows> ReadAsync<TRow>(
        CsvFormat csv,
        Stream source,
        TabularMap<TRow> map,
        Func<TRow, JsonElement> select,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(csv);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(select);
        var rows = new List<ScimSourceRow>();
        var destination = TabularBatchDestination.ForLocated<TRow>(
            (batch, token) =>
            {
                foreach (var located in batch)
                {
                    token.ThrowIfCancellationRequested();
                    if (Select(located.Item) is { } fields)
                    {
                        rows.Add(new ScimSourceRow(located.RecordNumber, fields));
                    }
                }

                return Task.CompletedTask;
            },
            s_batch);

        var parsed = await csv
            .ImportAsync(source, map, destination, s_options, cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        // WHY: Under the strict strategy one rejected record keeps every record from the destination, so the unread
        // records are the records read but not handed over. An incomplete parse stops before the end of the file;
        // the records after the stop are unknown, so at least one record counts as unread.
        var unread = Math.Max(0, parsed.RowsRead - rows.Count)
            + (parsed.IsComplete
                ? 0
                : 1);

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return new ScimCsvSourceRows(rows.ToImmutableArray(), (int)Math.Min(int.MaxValue, unread));

        JsonElement? Select(
            TRow item
        )
        {
            try
            {
                var fields = select(item);

                return fields.ValueKind == JsonValueKind.Object
                    ? fields.Clone()
                    : null;
            }

            // WHY: Catch-all boundary around a host callback: a failed selection counts as an unread record without
            // host detail, while cancellation and out-of-memory keep their identity.
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                return null;
            }
        }
    }
}
