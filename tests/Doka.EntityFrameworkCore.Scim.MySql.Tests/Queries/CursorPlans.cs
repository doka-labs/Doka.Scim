using System.Text.RegularExpressions;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Queries;

/// <summary>
/// Records the statements and read counts of the product queries between <see cref="Start" /> and the next check,
/// and checks their MariaDB plans with ANALYZE FORMAT=JSON.
/// </summary>
internal sealed partial class CursorPlans : DbCommandInterceptor
{
    private readonly List<int> _readCounts = [];
    private readonly List<(string Sql, MySqlParameter[] Args)> _reads = [];

    private bool _recording;

    // WHY: MariaDB 12.3 ANALYZE copies SQL literals such as _binary'...' into JSON string properties without JSON
    // escaping, so raw quote bytes and hexadecimal byte escapes of binary sort keys appear verbatim. Each string
    // property stays on one line, so its whole value is encoded again; the plan checks never read these values.
    [GeneratedRegex("^(?<head>\\s*\"[^\"\\\\]+\":\\s)\"(?<value>.*)\"(?<tail>,?)\\r?$", RegexOptions.CultureInvariant)]
    private static partial Regex StringProperty();

    public void Start()
    {
        _reads.Clear();
        _readCounts.Clear();
        _recording = true;
    }

    public override InterceptionResult DataReaderDisposing(
        DbCommand command,
        DataReaderDisposingEventData eventData,
        InterceptionResult result
    )
    {
        if (_recording)
        {
            _readCounts.Add(eventData.ReadCount);
        }

        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        if (_recording)
        {
            _reads.Add(
                (command.CommandText, command
                    .Parameters
                    .Cast<MySqlParameter>()
                    .Select(parameter => parameter.Clone())

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()));
        }

        return new ValueTask<InterceptionResult<DbDataReader>>(result);
    }

    /// <summary>
    /// Asserts the density probe of an allowed id group: it reads one row more than the group, and only a group
    /// beyond 128 ids reads the full id sort as well.
    /// </summary>
    internal void AssertDensityProbe(
        int groupSize,
        bool fullSort
    )
    {
        _recording = false;
        var index = _reads.FindIndex(query => query.Sql.StartsWith(
            "SELECT `s`.`IdOrderPrefix`",
            StringComparison.Ordinal));

        Assert.True(index >= 0);
        Assert.Equal(groupSize + 1, _readCounts[index]);
        Assert.Equal(
            fullSort,
            _reads.Any(query => query.Sql.StartsWith("SELECT `s`.`IdSort`", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Asserts the plans of a keyset page: the page statement reads the expected rows through the expected index,
    /// every table examines a bounded number of rows, and the inventory is scanned at most the expected number of
    /// times.
    /// </summary>
    internal async Task AssertKeysetPlansAsync(
        MySqlConnection connection,
        KeysetPlan expected,
        CancellationToken cancellationToken
    )
    {
        _recording = false;
        var inventoryPasses = 0;
        List<(JsonElement Plan, int Reads)> pages = [];
        for (var index = 0; index < _reads.Count; index++)
        {
            var (sql, args) = _reads[index];
            var plan = await AnalyzeAsync(connection, sql, args, cancellationToken);
            inventoryPasses += Tables(plan)
                .Count(table => table.TryGetProperty("r_rows", out var rows)
                    && rows.ValueKind == JsonValueKind.Number
                    && rows.GetDouble() >= MySqlCursorInventories.Size);

            if (sql.Contains(" AS `Branch`", StringComparison.Ordinal))
            {
                pages.Add((plan, _readCounts[index]));
            }
        }

        Assert.All(pages, page => Assert.Equal(expected.Reads, page.Reads));
        Assert.All(pages, page => AssertPagePlan(page.Plan, expected));
        Assert.InRange(inventoryPasses, 0, expected.MaxInventoryPasses);
    }

    /// <summary>
    /// Reads the plans of a restricted sort: whether the count reads attribute values, how many statements were
    /// planned, and how many of them use the scoped name index.
    /// </summary>
    internal async Task<RestrictedPlanEvidence> ReadRestrictedPlansAsync(
        MySqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        _recording = false;
        var countReadsAttributes = false;
        var plans = 0;
        var scopedNamePlans = 0;
        foreach (var (sql, args) in _reads)
        {
            var page = sql.Contains(" AS `Branch`", StringComparison.Ordinal);
            var count = sql.StartsWith("SELECT COUNT(", StringComparison.OrdinalIgnoreCase);
            if (!page
                && !count)
            {
                continue;
            }

            countReadsAttributes |= count && sql.Contains("ScimAttributeValues", StringComparison.Ordinal);
            var plan = await AnalyzeAsync(connection, sql, args, cancellationToken);
            if (Tables(plan)
                .Any(table => table.TryGetProperty("key", out var key)
                    && key.GetString() == "IX_Scale_ScimUsers_ScopedNameKey"))
            {
                scopedNamePlans++;
            }

            plans++;
        }

        return new RestrictedPlanEvidence(countReadsAttributes, plans, scopedNamePlans);
    }

    /// <summary>
    /// Reads the access of every recorded statement: the index of each table and the rows examined in it.
    /// </summary>
    internal async Task<IReadOnlyList<TableAccess>> ReadAccessAsync(
        MySqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        _recording = false;
        var accesses = new List<TableAccess>();
        foreach (var (sql, args) in _reads)
        {
            var plan = await AnalyzeAsync(connection, sql, args, cancellationToken);
            accesses.AddRange(
                Tables(plan)
                    .Select(table => new TableAccess(
                        table
                            .GetProperty("table_name")
                            .GetString()
                        ?? string.Empty,
                        table.TryGetProperty("key", out var key)
                            ? key.GetString()
                            : null,
                        Number(table, "r_rows") * Number(table, "r_loops")))
                    .ToArray());
        }

        return accesses;
    }

    private static double Number(
        JsonElement table,
        string name
    ) => table.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        ? value.GetDouble()
        : 0;

    private static void AssertPagePlan(
        JsonElement plan,
        KeysetPlan expected
    )
    {
        var tables = Tables(plan)
            .ToList();

        Assert.Contains(tables, table => table.TryGetProperty("key", out var key) && key.GetString() == expected.Index);
        Assert.All(
            tables
                .Where(table => table.TryGetProperty("r_rows", out var examined)
                    && examined.ValueKind == JsonValueKind.Number)
                .ToArray(),
            table => Assert.True(
                table
                    .GetProperty("r_rows")
                    .GetDouble()
                * table
                    .GetProperty("r_loops")
                    .GetDouble()
                <= expected.RowBound));
    }

    private static async Task<JsonElement> AnalyzeAsync(
        MySqlConnection connection,
        string sql,
        MySqlParameter[] args,
        CancellationToken cancellationToken
    )
    {
        await using var command = new MySqlCommand("ANALYZE FORMAT=JSON " + sql, connection);

        // WHY: The analysis runs as long as the statement takes; a command timeout would bound the test by wall-clock
        // time.
        command.CommandTimeout = 0;
        command.Parameters.AddRange(
            args
                .Select(parameter => parameter.Clone())
                .ToArray());

        return ParsePlan(
            (string)Assert.IsType<object>(await command.ExecuteScalarAsync(cancellationToken), exactMatch: false));
    }

    private static IEnumerable<JsonElement> Tables(
        JsonElement root
    )
    {
        var queue = new Stack<JsonElement>();
        queue.Push(root);
        while (queue.TryPop(out var item))
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                if (item.TryGetProperty("table_name", out _))
                {
                    yield return item;
                }

                foreach (var property in item.EnumerateObject())
                {
                    queue.Push(property.Value);
                }
            }
            else if (item.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in item.EnumerateArray())
                {
                    queue.Push(element);
                }
            }
        }
    }

    private static JsonElement ParsePlan(
        string text
    ) => JsonSerializer.Deserialize<JsonElement>(
        string.Join(
            '\n',
            text
                .Split('\n')
                .Select(line => StringProperty()
                    .Match(line) is { Success: true } property
                    ? property.Groups["head"].Value
                    + JsonSerializer.Serialize(property.Groups["value"].Value)
                    + property.Groups["tail"].Value
                    : line)
                .ToArray()));
}

/// <summary>
/// The expected plan of a keyset page: rows read, index used, row bound per table and inventory passes.
/// </summary>
internal sealed record KeysetPlan(
    int Reads,
    string Index,
    int RowBound,
    int MaxInventoryPasses
);

/// <summary>What the plans of a restricted sort read.</summary>
internal sealed record RestrictedPlanEvidence(
    bool CountReadsAttributeValues,
    int Plans,
    int ScopedNamePlans
);

/// <summary>The index a statement uses for one table and the rows it examined there.</summary>
internal sealed record TableAccess(
    string Table,
    string? Index,
    double Rows
);
