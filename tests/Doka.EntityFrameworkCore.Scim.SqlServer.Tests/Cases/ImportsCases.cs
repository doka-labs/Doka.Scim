namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimFileChannelTests : ScimFileChannelSpecification<SqlServerServer>
{
    public SqlServerScimFileChannelTests(
        SqlServerServer server
    ) : base(server) { }
}
