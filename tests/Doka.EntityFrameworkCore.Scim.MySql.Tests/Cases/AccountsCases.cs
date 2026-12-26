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

public sealed class MySqlScimAccountVariantRulesTests : ScimAccountVariantRulesSpecification<MySqlServer>
{
    public MySqlScimAccountVariantRulesTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimResourceChangeTests : ScimResourceChangeSpecification<MySqlServer>
{
    public MySqlScimResourceChangeTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class
    MySqlScimAccountRulesConcurrentWriteTests : ScimAccountRulesConcurrentWriteSpecification<MySqlServer>
{
    public MySqlScimAccountRulesConcurrentWriteTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAccountRuleTests : ScimAccountRuleSpecification<MySqlServer>
{
    public MySqlScimAccountRuleTests(
        MySqlServer server
    ) : base(server) { }
}
