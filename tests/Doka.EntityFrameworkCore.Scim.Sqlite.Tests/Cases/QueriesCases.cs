namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimIdentitySearchTests : ScimIdentitySearchSpecification<SqliteServer>
{
    public SqliteScimIdentitySearchTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class
    SqliteScimManagerDisplayVersionStorageTests : ScimManagerDisplayVersionStorageSpecification<SqliteServer>
{
    public SqliteScimManagerDisplayVersionStorageTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimSingleComplexSearchTests : ScimSingleComplexSearchSpecification<SqliteServer>
{
    public SqliteScimSingleComplexSearchTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimRelationalHashTests : ScimRelationalHashSpecification<SqliteServer>
{
    public SqliteScimRelationalHashTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimManagerDisplaySortTests : ScimManagerDisplaySortSpecification<SqliteServer>
{
    public SqliteScimManagerDisplaySortTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimRootSearchTests : ScimRootSearchSpecification<SqliteServer>
{
    public SqliteScimRootSearchTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimMembershipReferenceTests : ScimMembershipReferenceSpecification<SqliteServer>
{
    public SqliteScimMembershipReferenceTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimFilterEquivalenceTests : ScimFilterEquivalenceSpecification<SqliteServer>
{
    public SqliteScimFilterEquivalenceTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimKeysetPlanTests : ScimKeysetPlanSpecification<SqliteServer>
{
    public SqliteScimKeysetPlanTests(
        SqliteServer server
    ) : base(server) { }

    protected override Task<string> ExplainAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        command.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;

        return ReadTextAsync(command, 3, cancellationToken);
    }

    protected override void AssertBounded(
        string plan
    ) => Assert.DoesNotContain("SCAN s", plan, StringComparison.Ordinal);
}
