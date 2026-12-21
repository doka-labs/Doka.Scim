namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimMembershipTests : ScimMembershipSpecification<SqlServerServer>
{
    public SqlServerScimMembershipTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimMembershipPatchTests : ScimMembershipPatchSpecification<SqlServerServer>
{
    public SqlServerScimMembershipPatchTests(
        SqlServerServer server
    ) : base(server) { }
}
