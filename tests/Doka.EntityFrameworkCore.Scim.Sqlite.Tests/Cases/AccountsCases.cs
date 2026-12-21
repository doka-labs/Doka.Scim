namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimAccountProjectionTests : ScimAccountProjectionSpecification<SqliteServer>
{
    public SqliteScimAccountProjectionTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAccountDeletionTests : ScimAccountDeletionSpecification<SqliteServer>
{
    public SqliteScimAccountDeletionTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimUnboundGenerationTests : ScimUnboundGenerationSpecification<SqliteServer>
{
    public SqliteScimUnboundGenerationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAccountProjectionHostTests : ScimAccountProjectionHostSpecification<SqliteServer>
{
    public SqliteScimAccountProjectionHostTests(
        SqliteServer server
    ) : base(server) { }
}
