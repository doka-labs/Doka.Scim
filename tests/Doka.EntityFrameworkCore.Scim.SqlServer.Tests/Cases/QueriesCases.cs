using System.Text.RegularExpressions;

namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimIdentitySearchTests : ScimIdentitySearchSpecification<SqlServerServer>
{
    public SqlServerScimIdentitySearchTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class
    SqlServerScimManagerDisplayVersionStorageTests : ScimManagerDisplayVersionStorageSpecification<SqlServerServer>
{
    public SqlServerScimManagerDisplayVersionStorageTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimSingleComplexSearchTests : ScimSingleComplexSearchSpecification<SqlServerServer>
{
    public SqlServerScimSingleComplexSearchTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimRelationalHashTests : ScimRelationalHashSpecification<SqlServerServer>
{
    public SqlServerScimRelationalHashTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimManagerDisplaySortTests : ScimManagerDisplaySortSpecification<SqlServerServer>
{
    public SqlServerScimManagerDisplaySortTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimRootSearchTests : ScimRootSearchConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimRootSearchTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimMembershipReferenceTests : ScimMembershipReferenceSpecification<SqlServerServer>
{
    public SqlServerScimMembershipReferenceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimFilterEquivalenceTests : ScimFilterEquivalenceSpecification<SqlServerServer>
{
    public SqlServerScimFilterEquivalenceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimKeysetPlanTests : ScimKeysetPlanSpecification<SqlServerServer>
{
    public SqlServerScimKeysetPlanTests(
        SqlServerServer server
    ) : base(server) { }

    // WHY: The planner reads a table of a few pages as a whole and then looks up a resource for each of its rows. The
    // counts describe a large inventory, in which both tables are too expensive for that. The number of processors and
    // the load decide about a parallel plan, and the inserts decide when the statistics are refreshed. One thread and
    // a full scan of the statistics take both out of the choice of the plan.
    protected override string Statistics => """
        ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = 1;
        UPDATE STATISTICS [Plan_ScimResources] WITH FULLSCAN;
        UPDATE STATISTICS [Plan_ScimAttributeValues] WITH FULLSCAN;
        UPDATE STATISTICS [Plan_ScimResources] WITH ROWCOUNT = 1000000, PAGECOUNT = 1000000;
        UPDATE STATISTICS [Plan_ScimAttributeValues] WITH ROWCOUNT = 1000000, PAGECOUNT = 1000000;
        """;

    protected override async Task<string> ExplainAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        await SwitchPlansAsync(command, "ON", cancellationToken);
        var plan = await ReadPlanAsync(command, cancellationToken);
        await SwitchPlansAsync(command, "OFF", cancellationToken);

        return plan;
    }

    protected override void AssertBounded(
        string plan
    )
    {
        var rows = Regex
            .Split(plan, "(?=<RelOp )", RegexOptions.CultureInvariant)
            .Where(node => Regex.IsMatch(
                node,
                "<Object [^>]*Table=\"\\[Plan_ScimResources\\]\"",
                RegexOptions.CultureInvariant))
            .SelectMany(node => Regex.Matches(node, "ActualRows(?:Read)?=\"(\\d+)\"", RegexOptions.CultureInvariant))
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .ToArray();

        Assert.True(Array.TrueForAll(rows, count => count <= 100), plan);
    }

    private static async Task SwitchPlansAsync(
        DbCommand command,
        string state,
        CancellationToken cancellationToken
    )
    {
        await using var session = Assert
            .IsType<SqlConnection>(command.Connection)
            .CreateCommand();

        session.CommandText = "SET STATISTICS XML " + state;
        await session.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Reads the plan, which the server returns in a result of its own after the rows.</summary>
    private static async Task<string> ReadPlanAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        var plan = string.Empty;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        do
        {
            var isPlan = reader.FieldCount == 1
                && reader
                    .GetName(0)
                    .Contains("Showplan", StringComparison.Ordinal);

            while (await reader.ReadAsync(cancellationToken))
            {
                plan += isPlan
                    ? reader.GetString(0)
                    : string.Empty;
            }
        } while (await reader.NextResultAsync(cancellationToken));

        return plan;
    }
}
