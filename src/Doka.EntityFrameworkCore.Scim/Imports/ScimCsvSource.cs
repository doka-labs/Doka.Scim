namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reads the typed Doka.Tabular CSV rows of a source file into records for a source sync.</summary>
/// <remarks>
///     A record the parser does not hand over, or whose selection fails, is listed as unread with its position and
///     its error code; its key is unknown, so a complete sync withholds the removals of its kind. Under the strict
///     strategy of Doka.Tabular one rejected record withholds every record.
/// </remarks>
[PublicAPI]
public static class ScimCsvSource
{
    // WHY: Unset call settings take the settings of the format, so the host's format decides the error strategy.
    private static readonly CsvImportOptions s_options = new() { IncludeRejectedRecordLocations = true };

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
        var unread = new List<ScimUnreadRecord>();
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
                    else
                    {
                        unread.Add(new ScimUnreadRecord(located.RecordNumber, ScimUnreadRecord.SelectionFailed));
                    }
                }

                return Task.CompletedTask;
            },
            s_batch);

        var parsed = await csv
            .ImportAsync(source, map, destination, s_options, cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        AddRejected(parsed, unread);

        // WHY: Under the strict strategy one rejected record keeps every record from the destination. The report names
        // only the rejected ones, so one entry without a position stands for the others.
        if (parsed.RowsRead > rows.Count + unread.Count)
        {
            unread.Add(new ScimUnreadRecord(null, ScimUnreadRecord.Withheld));
        }

        // WHY: An incomplete parse stops before the end of the file. The records after the stop are unknown.
        if (!parsed.IsComplete)
        {
            unread.Add(
                new ScimUnreadRecord(
                    parsed.FatalError?.Location.RecordNumber is { } stop && unread.All(item => item.Position != stop)
                        ? stop
                        : null,
                    parsed.FatalError?.Code.Value ?? ScimUnreadRecord.Rejected));
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return new ScimCsvSourceRows(
            rows.ToImmutableArray(),
            unread
                .OrderBy(record => record.Position ?? long.MaxValue)
                .ToImmutableArray());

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

    /// <summary>Lists every record the parser rejected with the code of its first error.</summary>
    private static void AddRejected<TRow>(
        ImportReport<TRow> parsed,
        List<ScimUnreadRecord> unread
    )
    {
        var codes = new Dictionary<long, string>();
        foreach (var error in parsed.Errors)
        {
            if (error.Location.RecordNumber is { } position)
            {
                codes.TryAdd(position, error.Code.Value);
            }
        }

        // WHY: The error details are limited, so a rejected record may have none; its position is still known.
        foreach (var location in parsed.RejectedRecordLocations)
        {
            unread.Add(
                new ScimUnreadRecord(
                    location.RecordNumber,
                    codes.GetValueOrDefault(location.RecordNumber, ScimUnreadRecord.Rejected)));
        }
    }
}
