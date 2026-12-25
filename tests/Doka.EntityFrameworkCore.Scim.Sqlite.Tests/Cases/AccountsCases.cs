namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimAccountProjectionTests : ScimAccountProjectionSpecification<SqliteServer>
{
    public SqliteScimAccountProjectionTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAccountDeletionTests : ScimAccountDeletionSpecification<SqliteServer>
{
    public SqliteScimAccountDeletionTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimUnboundGenerationTests : ScimUnboundGenerationSpecification<SqliteServer>
{
    public SqliteScimUnboundGenerationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAccountProjectionHostTests : ScimAccountProjectionHostSpecification<SqliteServer>
{
    public SqliteScimAccountProjectionHostTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAccountVariantRulesTests : ScimAccountVariantRulesSpecification<SqliteServer>
{
    public SqliteScimAccountVariantRulesTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimResourceChangeTests : ScimResourceChangeSpecification<SqliteServer>
{
    public SqliteScimResourceChangeTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAccountRuleTests : ScimAccountRuleSpecification<SqliteServer>
{
    public SqliteScimAccountRuleTests(
        SqliteServer server
    ) : base(server) { }
}
