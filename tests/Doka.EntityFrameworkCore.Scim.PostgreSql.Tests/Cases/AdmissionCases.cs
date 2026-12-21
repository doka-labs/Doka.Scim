namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimSharedAdmissionTests : ScimSharedAdmissionSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSharedAdmissionTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAdmissionTests : ScimAdmissionSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAdmissionTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAdmissionQueueTests : ScimAdmissionQueueSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAdmissionQueueTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimBulkIsolationTests : ScimBulkIsolationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimBulkIsolationTests(
        PostgreSqlServer server
    ) : base(server) { }
}
