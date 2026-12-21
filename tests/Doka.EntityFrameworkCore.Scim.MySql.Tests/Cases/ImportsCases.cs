namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimFileChannelTests : ScimFileChannelSpecification<MySqlServer>
{
    public MySqlScimFileChannelTests(
        MySqlServer server
    ) : base(server) { }
}
