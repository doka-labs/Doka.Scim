namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimFileChannelTests : ScimFileChannelSpecification<SqliteServer>
{
    public SqliteScimFileChannelTests(
        SqliteServer server
    ) : base(server) { }
}
