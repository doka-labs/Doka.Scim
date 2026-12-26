namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimAccountProjectionTests : ScimAccountProjectionSpecification<SqlServerServer>
{
    public SqlServerScimAccountProjectionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAccountDeletionTests : ScimAccountDeletionConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimAccountDeletionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimUnboundGenerationTests : ScimUnboundGenerationSpecification<SqlServerServer>
{
    public SqlServerScimUnboundGenerationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class
    SqlServerScimAccountProjectionHostTests : ScimAccountProjectionHostConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimAccountProjectionHostTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAccountVariantRulesTests : ScimAccountVariantRulesSpecification<SqlServerServer>
{
    public SqlServerScimAccountVariantRulesTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimResourceChangeTests : ScimResourceChangeSpecification<SqlServerServer>
{
    public SqlServerScimResourceChangeTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class
    SqlServerScimAccountRulesConcurrentWriteTests : ScimAccountRulesConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimAccountRulesConcurrentWriteTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAccountRuleTests : ScimAccountRuleSpecification<SqlServerServer>
{
    public SqlServerScimAccountRuleTests(
        SqlServerServer server
    ) : base(server) { }
}
