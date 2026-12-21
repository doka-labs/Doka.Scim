namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimMembershipTests : ScimMembershipSpecification<SqliteServer>
{
    public SqliteScimMembershipTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimMembershipPatchTests : ScimMembershipPatchSpecification<SqliteServer>
{
    public SqliteScimMembershipPatchTests(
        SqliteServer server
    ) : base(server) { }
}
