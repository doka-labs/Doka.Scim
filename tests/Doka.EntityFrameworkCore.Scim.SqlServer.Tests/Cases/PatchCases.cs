namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimPatchSelectorTests : ScimPatchSelectorConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimPatchSelectorTests(
        SqlServerServer server
    ) : base(server) { }
}
