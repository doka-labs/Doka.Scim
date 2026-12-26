using System.Text.RegularExpressions;

namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimIdentitySearchTests : ScimIdentitySearchSpecification<PostgreSqlServer>
{
    public PostgreSqlScimIdentitySearchTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimManagerDisplayVersionStorageTests : ScimManagerDisplayVersionStorageSpecification<PostgreSqlServer>
{
    public PostgreSqlScimManagerDisplayVersionStorageTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimSingleComplexSearchTests : ScimSingleComplexSearchSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSingleComplexSearchTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimRelationalHashTests : ScimRelationalHashSpecification<PostgreSqlServer>
{
    public PostgreSqlScimRelationalHashTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimManagerDisplaySortTests : ScimManagerDisplaySortSpecification<PostgreSqlServer>
{
    public PostgreSqlScimManagerDisplaySortTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimRootSearchTests : ScimRootSearchConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimRootSearchTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimMembershipReferenceTests : ScimMembershipReferenceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimMembershipReferenceTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimFilterEquivalenceTests : ScimFilterEquivalenceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimFilterEquivalenceTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimKeysetPlanTests : ScimKeysetPlanSpecification<PostgreSqlServer>
{
    public PostgreSqlScimKeysetPlanTests(
        PostgreSqlServer server
    ) : base(server) { }

    protected override string Statistics => "ANALYZE";

    protected override Task<string> ExplainAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        command.CommandText = "EXPLAIN (ANALYZE, COSTS OFF, TIMING OFF) " + command.CommandText;

        return ReadTextAsync(command, 0, cancellationToken);
    }

    protected override void AssertBounded(
        string plan
    ) => Assert.All(
        Regex
            .Split(plan, @"\n(?=\s*->)", RegexOptions.CultureInvariant)
            .Where(node => node.Contains("Plan_ScimResources", StringComparison.Ordinal))
            .SelectMany(node => Regex.Matches(
                node,
                @"(?:rows=|Rows Removed by [^:]+: )(\d+)",
                RegexOptions.CultureInvariant))
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)),
        rows => Assert.InRange(rows, 0, 100));
}
