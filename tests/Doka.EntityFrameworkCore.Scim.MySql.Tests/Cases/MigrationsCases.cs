namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimSafeMigrationsTests : ScimSafeMigrationsSpecification<MySqlServer>
{
    public MySqlScimSafeMigrationsTests(
        MySqlServer server
    ) : base(server) { }
}
