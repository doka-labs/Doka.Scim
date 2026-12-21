namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimSharedTransactionTests : ScimSharedTransactionSpecification<MySqlServer>
{
    public MySqlScimSharedTransactionTests(
        MySqlServer server
    ) : base(server) { }
}
