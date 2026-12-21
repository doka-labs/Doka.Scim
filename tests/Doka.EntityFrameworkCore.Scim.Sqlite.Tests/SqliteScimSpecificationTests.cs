namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimFdoDeliveryTests : ScimFdoDeliverySpecification<SqliteServer>
{
    public SqliteScimFdoDeliveryTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimMembershipPrefixTests : ScimMembershipPrefixSpecification<SqliteServer>
{
    public SqliteScimMembershipPrefixTests(
        SqliteServer server
    ) : base(server) { }
}
