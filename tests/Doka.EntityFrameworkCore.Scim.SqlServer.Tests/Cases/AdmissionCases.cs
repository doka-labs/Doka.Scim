namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimSharedAdmissionTests : ScimSharedAdmissionSpecification<SqlServerServer>
{
    public SqlServerScimSharedAdmissionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAdmissionTests : ScimAdmissionSpecification<SqlServerServer>
{
    public SqlServerScimAdmissionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAdmissionQueueTests : ScimAdmissionQueueSpecification<SqlServerServer>
{
    public SqlServerScimAdmissionQueueTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimBulkIsolationTests : ScimBulkIsolationSpecification<SqlServerServer>
{
    public SqlServerScimBulkIsolationTests(
        SqlServerServer server
    ) : base(server) { }
}
