namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimTargetDeliveryTests : ScimTargetDeliverySpecification<MySqlServer>
{
    public MySqlScimTargetDeliveryTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimLifecycleAcceptanceTests : ScimLifecycleAcceptanceSpecification<MySqlServer>
{
    public MySqlScimLifecycleAcceptanceTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimChannelFeedTests : ScimChannelFeedSpecification<MySqlServer>
{
    public MySqlScimChannelFeedTests(
        MySqlServer server
    ) : base(server) { }
}
