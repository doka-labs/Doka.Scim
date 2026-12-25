namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimTypedAttributeTests : ScimTypedAttributeSpecification<SqlServerServer>
{
    public SqlServerScimTypedAttributeTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimGeneratedAttributeTests : ScimGeneratedAttributeSpecification<SqlServerServer>
{
    public SqlServerScimGeneratedAttributeTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimCustomAttributeTests : ScimCustomAttributeConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimCustomAttributeTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimMemberCarrierTests : ScimMemberCarrierSpecification<SqlServerServer>
{
    public SqlServerScimMemberCarrierTests(
        SqlServerServer server
    ) : base(server) { }
}
