namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimDeviceCreatorTests : ScimDeviceCreatorSpecification<SqlServerServer>
{
    public SqlServerScimDeviceCreatorTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimDeviceDeletePolicyTests : ScimDeviceDeletePolicySpecification<SqlServerServer>
{
    public SqlServerScimDeviceDeletePolicyTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimDeviceGrantsTests : ScimDeviceGrantsSpecification<SqlServerServer>
{
    public SqlServerScimDeviceGrantsTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimEnterpriseEndpointTests : ScimEnterpriseEndpointSpecification<SqlServerServer>
{
    public SqlServerScimEnterpriseEndpointTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimBleAddressDefaultTests : ScimBleAddressDefaultSpecification<SqlServerServer>
{
    public SqlServerScimBleAddressDefaultTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimDeviceGrantTests : ScimDeviceGrantSpecification<SqlServerServer>
{
    public SqlServerScimDeviceGrantTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimDeviceStorageTests : ScimDeviceStorageSpecification<SqlServerServer>
{
    public SqlServerScimDeviceStorageTests(
        SqlServerServer server
    ) : base(server) { }
}
