namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimTargetDeliveryTests : ScimTargetDeliverySpecification<PostgreSqlServer>
{
    public PostgreSqlScimTargetDeliveryTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimLifecycleAcceptanceTests : ScimLifecycleAcceptanceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimLifecycleAcceptanceTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimChannelFeedTests : ScimChannelFeedSpecification<PostgreSqlServer>
{
    public PostgreSqlScimChannelFeedTests(
        PostgreSqlServer server
    ) : base(server) { }
}
