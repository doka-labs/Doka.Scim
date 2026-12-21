namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimTargetDeliveryTests : ScimTargetDeliverySpecification<SqliteServer>
{
    public SqliteScimTargetDeliveryTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimLifecycleAcceptanceTests : ScimLifecycleAcceptanceSpecification<SqliteServer>
{
    public SqliteScimLifecycleAcceptanceTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimChannelFeedTests : ScimChannelFeedSpecification<SqliteServer>
{
    public SqliteScimChannelFeedTests(
        SqliteServer server
    ) : base(server) { }
}
