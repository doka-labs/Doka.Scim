namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimMembershipTests : ScimMembershipSpecification<MySqlServer>
{
    public MySqlScimMembershipTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimMembershipPatchTests : ScimMembershipPatchSpecification<MySqlServer>
{
    public MySqlScimMembershipPatchTests(
        MySqlServer server
    ) : base(server) { }
}
