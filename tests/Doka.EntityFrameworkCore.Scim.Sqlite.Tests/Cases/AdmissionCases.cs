namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimSharedAdmissionTests : ScimSharedAdmissionSpecification<SqliteServer>
{
    public SqliteScimSharedAdmissionTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAdmissionTests : ScimAdmissionSpecification<SqliteServer>
{
    public SqliteScimAdmissionTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAdmissionQueueTests : ScimAdmissionQueueSpecification<SqliteServer>
{
    public SqliteScimAdmissionQueueTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimBulkIsolationTests : ScimBulkIsolationSpecification<SqliteServer>
{
    public SqliteScimBulkIsolationTests(
        SqliteServer server
    ) : base(server) { }
}
