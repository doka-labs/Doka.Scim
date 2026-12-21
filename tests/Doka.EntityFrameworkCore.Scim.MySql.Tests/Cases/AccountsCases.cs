namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimAccountProjectionTests : ScimAccountProjectionSpecification<MySqlServer>
{
    public MySqlScimAccountProjectionTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAccountDeletionTests : ScimAccountDeletionConcurrentWriteSpecification<MySqlServer>
{
    public MySqlScimAccountDeletionTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimUnboundGenerationTests : ScimUnboundGenerationSpecification<MySqlServer>
{
    public MySqlScimUnboundGenerationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class
    MySqlScimAccountProjectionHostTests : ScimAccountProjectionHostConcurrentWriteSpecification<MySqlServer>
{
    public MySqlScimAccountProjectionHostTests(
        MySqlServer server
    ) : base(server) { }
}
