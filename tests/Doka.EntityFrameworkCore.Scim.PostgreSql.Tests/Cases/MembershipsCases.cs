namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimMembershipTests : ScimMembershipSpecification<PostgreSqlServer>
{
    public PostgreSqlScimMembershipTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimMembershipPatchTests : ScimMembershipPatchSpecification<PostgreSqlServer>
{
    public PostgreSqlScimMembershipPatchTests(
        PostgreSqlServer server
    ) : base(server) { }
}
