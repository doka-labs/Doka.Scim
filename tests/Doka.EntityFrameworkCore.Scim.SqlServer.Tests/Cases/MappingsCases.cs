namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimSharedTransactionTests : ScimSharedTransactionSpecification<SqlServerServer>
{
    public SqlServerScimSharedTransactionTests(
        SqlServerServer server
    ) : base(server) { }
}
