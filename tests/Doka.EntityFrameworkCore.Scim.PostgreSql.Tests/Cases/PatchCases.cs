namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimPatchSelectorTests : ScimPatchSelectorConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimPatchSelectorTests(
        PostgreSqlServer server
    ) : base(server) { }
}
