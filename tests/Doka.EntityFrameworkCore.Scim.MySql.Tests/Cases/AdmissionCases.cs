namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimSharedAdmissionTests : ScimSharedAdmissionSpecification<MySqlServer>
{
    public MySqlScimSharedAdmissionTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAdmissionTests : ScimAdmissionSpecification<MySqlServer>
{
    public MySqlScimAdmissionTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAdmissionQueueTests : ScimAdmissionQueueSpecification<MySqlServer>
{
    public MySqlScimAdmissionQueueTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimBulkIsolationTests : ScimBulkIsolationSpecification<MySqlServer>
{
    public MySqlScimBulkIsolationTests(
        MySqlServer server
    ) : base(server) { }
}
