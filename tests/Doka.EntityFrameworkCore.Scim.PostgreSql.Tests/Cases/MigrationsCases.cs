namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimSafeMigrationsTests : ScimSafeMigrationsSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSafeMigrationsTests(
        PostgreSqlServer server
    ) : base(server) { }
}
