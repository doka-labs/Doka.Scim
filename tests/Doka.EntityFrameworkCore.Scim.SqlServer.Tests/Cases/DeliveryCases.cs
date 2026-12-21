namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimTargetDeliveryTests : ScimTargetDeliverySpecification<SqlServerServer>
{
    public SqlServerScimTargetDeliveryTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimLifecycleAcceptanceTests : ScimLifecycleAcceptanceSpecification<SqlServerServer>
{
    public SqlServerScimLifecycleAcceptanceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimChannelFeedTests : ScimChannelFeedSpecification<SqlServerServer>
{
    public SqlServerScimChannelFeedTests(
        SqlServerServer server
    ) : base(server) { }
}
