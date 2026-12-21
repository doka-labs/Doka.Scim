namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimEntraCompatibilityTests : ScimEntraCompatibilitySpecification<SqlServerServer>
{
    public SqlServerScimEntraCompatibilityTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimEntraActivationRaceTests : ScimEntraActivationRaceSpecification<SqlServerServer>
{
    public SqlServerScimEntraActivationRaceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimEntraUniquenessTests : ScimEntraUniquenessSpecification<SqlServerServer>
{
    public SqlServerScimEntraUniquenessTests(
        SqlServerServer server
    ) : base(server) { }
}
