namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimFileChannelTests : ScimFileChannelSpecification<PostgreSqlServer>
{
    public PostgreSqlScimFileChannelTests(
        PostgreSqlServer server
    ) : base(server) { }
}
