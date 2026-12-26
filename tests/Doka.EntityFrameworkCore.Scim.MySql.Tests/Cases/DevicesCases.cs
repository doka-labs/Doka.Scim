namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimDeviceCreatorTests : ScimDeviceCreatorSpecification<MySqlServer>
{
    public MySqlScimDeviceCreatorTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimDeviceDeletePolicyTests : ScimDeviceDeletePolicySpecification<MySqlServer>
{
    public MySqlScimDeviceDeletePolicyTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimDeviceGrantsTests : ScimDeviceGrantsSpecification<MySqlServer>
{
    public MySqlScimDeviceGrantsTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimEnterpriseEndpointTests : ScimEnterpriseEndpointSpecification<MySqlServer>
{
    public MySqlScimEnterpriseEndpointTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimBleAddressDefaultTests : ScimBleAddressDefaultSpecification<MySqlServer>
{
    public MySqlScimBleAddressDefaultTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimDeviceGrantTests : ScimDeviceGrantSpecification<MySqlServer>
{
    public MySqlScimDeviceGrantTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimDeviceStorageTests : ScimDeviceStorageSpecification<MySqlServer>
{
    public MySqlScimDeviceStorageTests(
        MySqlServer server
    ) : base(server) { }
}
