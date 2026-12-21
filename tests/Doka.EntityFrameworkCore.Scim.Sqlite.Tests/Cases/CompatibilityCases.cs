namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimEntraCompatibilityTests : ScimEntraCompatibilitySpecification<SqliteServer>
{
    public SqliteScimEntraCompatibilityTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimEntraActivationRaceTests : ScimEntraActivationRaceSpecification<SqliteServer>
{
    public SqliteScimEntraActivationRaceTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimEntraUniquenessTests : ScimEntraUniquenessSpecification<SqliteServer>
{
    public SqliteScimEntraUniquenessTests(
        SqliteServer server
    ) : base(server) { }
}
