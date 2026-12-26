namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimDeviceCreatorTests : ScimDeviceCreatorSpecification<PostgreSqlServer>
{
    public PostgreSqlScimDeviceCreatorTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimDeviceDeletePolicyTests : ScimDeviceDeletePolicySpecification<PostgreSqlServer>
{
    public PostgreSqlScimDeviceDeletePolicyTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimDeviceGrantsTests : ScimDeviceGrantsSpecification<PostgreSqlServer>
{
    public PostgreSqlScimDeviceGrantsTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimEnterpriseEndpointTests : ScimEnterpriseEndpointSpecification<PostgreSqlServer>
{
    public PostgreSqlScimEnterpriseEndpointTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimBleAddressDefaultTests : ScimBleAddressDefaultSpecification<PostgreSqlServer>
{
    public PostgreSqlScimBleAddressDefaultTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimDeviceGrantTests : ScimDeviceGrantSpecification<PostgreSqlServer>
{
    public PostgreSqlScimDeviceGrantTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimDeviceStorageTests : ScimDeviceStorageSpecification<PostgreSqlServer>
{
    public PostgreSqlScimDeviceStorageTests(
        PostgreSqlServer server
    ) : base(server) { }
}
