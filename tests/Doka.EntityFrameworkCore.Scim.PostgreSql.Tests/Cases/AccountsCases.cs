namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimAccountProjectionTests : ScimAccountProjectionSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAccountProjectionTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimAccountDeletionTests : ScimAccountDeletionConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAccountDeletionTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimUnboundGenerationTests : ScimUnboundGenerationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimUnboundGenerationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimAccountProjectionHostTests : ScimAccountProjectionHostConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAccountProjectionHostTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAccountVariantRulesTests : ScimAccountVariantRulesSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAccountVariantRulesTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimResourceChangeTests : ScimResourceChangeSpecification<PostgreSqlServer>
{
    public PostgreSqlScimResourceChangeTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimAccountRulesConcurrentWriteTests : ScimAccountRulesConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAccountRulesConcurrentWriteTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAccountRuleTests : ScimAccountRuleSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAccountRuleTests(
        PostgreSqlServer server
    ) : base(server) { }
}
