namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimPatchSelectorTests : ScimPatchSelectorSpecification<SqliteServer>
{
    public SqliteScimPatchSelectorTests(
        SqliteServer server
    ) : base(server) { }
}
