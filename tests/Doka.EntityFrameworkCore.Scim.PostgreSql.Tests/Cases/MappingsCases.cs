namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimSharedTransactionTests : ScimSharedTransactionSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSharedTransactionTests(
        PostgreSqlServer server
    ) : base(server) { }
}
