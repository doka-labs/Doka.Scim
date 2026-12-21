namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimMembershipPrefixTests : ScimMembershipPrefixSpecification<SqlServerServer>
{
    public SqlServerScimMembershipPrefixTests(
        SqlServerServer server
    ) : base(server) { }
}
