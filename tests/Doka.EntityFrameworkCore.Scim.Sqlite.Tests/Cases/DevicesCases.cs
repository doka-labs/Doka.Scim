namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimDeviceCreatorTests : ScimDeviceCreatorSpecification<SqliteServer>
{
    public SqliteScimDeviceCreatorTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimDeviceDeletePolicyTests : ScimDeviceDeletePolicySpecification<SqliteServer>
{
    public SqliteScimDeviceDeletePolicyTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimDeviceGrantsTests : ScimDeviceGrantsSpecification<SqliteServer>
{
    public SqliteScimDeviceGrantsTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimEnterpriseEndpointTests : ScimEnterpriseEndpointSpecification<SqliteServer>
{
    public SqliteScimEnterpriseEndpointTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimBleAddressDefaultTests : ScimBleAddressDefaultSpecification<SqliteServer>
{
    public SqliteScimBleAddressDefaultTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimDeviceGrantTests : ScimDeviceGrantSpecification<SqliteServer>
{
    public SqliteScimDeviceGrantTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimDeviceStorageTests : ScimDeviceStorageSpecification<SqliteServer>
{
    public SqliteScimDeviceStorageTests(
        SqliteServer server
    ) : base(server) { }
}
