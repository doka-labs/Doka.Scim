namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimTypedAttributeTests : ScimTypedAttributeSpecification<MySqlServer>
{
    public MySqlScimTypedAttributeTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimGeneratedAttributeTests : ScimGeneratedAttributeSpecification<MySqlServer>
{
    public MySqlScimGeneratedAttributeTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimCustomAttributeTests : ScimCustomAttributeConcurrentWriteSpecification<MySqlServer>
{
    public MySqlScimCustomAttributeTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimMemberCarrierTests : ScimMemberCarrierSpecification<MySqlServer>
{
    public MySqlScimMemberCarrierTests(
        MySqlServer server
    ) : base(server) { }
}
