namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimEntraCompatibilityTests : ScimEntraCompatibilitySpecification<PostgreSqlServer>
{
    public PostgreSqlScimEntraCompatibilityTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimEntraActivationRaceTests : ScimEntraActivationRaceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimEntraActivationRaceTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimEntraUniquenessTests : ScimEntraUniquenessSpecification<PostgreSqlServer>
{
    public PostgreSqlScimEntraUniquenessTests(
        PostgreSqlServer server
    ) : base(server) { }
}
