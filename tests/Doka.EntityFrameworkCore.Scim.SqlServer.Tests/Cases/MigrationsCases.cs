namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimSafeMigrationsTests : ScimSafeMigrationsSpecification<SqlServerServer>
{
    public SqlServerScimSafeMigrationsTests(
        SqlServerServer server
    ) : base(server) { }
}
