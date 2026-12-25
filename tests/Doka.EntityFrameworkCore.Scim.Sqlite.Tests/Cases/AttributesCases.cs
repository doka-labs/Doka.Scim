namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimTypedAttributeTests : ScimTypedAttributeSpecification<SqliteServer>
{
    public SqliteScimTypedAttributeTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimGeneratedAttributeTests : ScimGeneratedAttributeSpecification<SqliteServer>
{
    public SqliteScimGeneratedAttributeTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimCustomAttributeTests : ScimCustomAttributeSpecification<SqliteServer>
{
    public SqliteScimCustomAttributeTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimMemberCarrierTests : ScimMemberCarrierSpecification<SqliteServer>
{
    public SqliteScimMemberCarrierTests(
        SqliteServer server
    ) : base(server) { }
}
