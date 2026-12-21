namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimCredentialTests : ScimCredentialSpecification<SqliteServer>
{
    public SqliteScimCredentialTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimPassKeyQueryTests : ScimPassKeyQuerySpecification<SqliteServer>
{
    public SqliteScimPassKeyQueryTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimIndexKeyEnvelopeTests : ScimIndexKeyEnvelopeSpecification<SqliteServer>
{
    public SqliteScimIndexKeyEnvelopeTests(
        SqliteServer server
    ) : base(server) { }
}
