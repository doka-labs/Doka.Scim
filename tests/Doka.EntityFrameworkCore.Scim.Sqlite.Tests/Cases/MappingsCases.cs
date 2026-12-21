namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimSharedTransactionTests : ScimSharedTransactionSpecification<SqliteServer>
{
    public SqliteScimSharedTransactionTests(
        SqliteServer server
    ) : base(server) { }
}
