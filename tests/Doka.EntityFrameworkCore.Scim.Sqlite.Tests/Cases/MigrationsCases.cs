namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimSafeMigrationsTests : ScimSafeMigrationsSpecification<SqliteServer>
{
    public SqliteScimSafeMigrationsTests(
        SqliteServer server
    ) : base(server) { }
}
