namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimPatchSelectorTests : ScimPatchSelectorConcurrentWriteSpecification<MySqlServer>
{
    public MySqlScimPatchSelectorTests(
        MySqlServer server
    ) : base(server) { }
}
