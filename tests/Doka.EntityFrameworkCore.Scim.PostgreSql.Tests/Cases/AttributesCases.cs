namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimTypedAttributeTests : ScimTypedAttributeSpecification<PostgreSqlServer>
{
    public PostgreSqlScimTypedAttributeTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimGeneratedAttributeTests : ScimGeneratedAttributeSpecification<PostgreSqlServer>
{
    public PostgreSqlScimGeneratedAttributeTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimCustomAttributeTests : ScimCustomAttributeConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimCustomAttributeTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimMemberCarrierTests : ScimMemberCarrierSpecification<PostgreSqlServer>
{
    public PostgreSqlScimMemberCarrierTests(
        PostgreSqlServer server
    ) : base(server) { }
}
