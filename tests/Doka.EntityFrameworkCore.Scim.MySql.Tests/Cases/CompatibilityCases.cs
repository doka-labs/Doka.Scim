namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimEntraCompatibilityTests : ScimEntraCompatibilitySpecification<MySqlServer>
{
    public MySqlScimEntraCompatibilityTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimEntraActivationRaceTests : ScimEntraActivationRaceSpecification<MySqlServer>
{
    public MySqlScimEntraActivationRaceTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimEntraUniquenessTests : ScimEntraUniquenessSpecification<MySqlServer>
{
    public MySqlScimEntraUniquenessTests(
        MySqlServer server
    ) : base(server) { }
}
