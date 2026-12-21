namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimAccountProjectionTests : ScimAccountProjectionSpecification<SqlServerServer>
{
    public SqlServerScimAccountProjectionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAccountDeletionTests : ScimAccountDeletionConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimAccountDeletionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimUnboundGenerationTests : ScimUnboundGenerationSpecification<SqlServerServer>
{
    public SqlServerScimUnboundGenerationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class
    SqlServerScimAccountProjectionHostTests : ScimAccountProjectionHostConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimAccountProjectionHostTests(
        SqlServerServer server
    ) : base(server) { }
}
