namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimJournalTests : ScimJournalSpecification<SqliteServer>
{
    public SqliteScimJournalTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimWriteConfirmationTests : ScimWriteConfirmationSpecification<SqliteServer>
{
    public SqliteScimWriteConfirmationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimJournalReadTests : ScimJournalReadSpecification<SqliteServer>
{
    public SqliteScimJournalReadTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimJournalRetentionTests : ScimJournalRetentionSpecification<SqliteServer>
{
    public SqliteScimJournalRetentionTests(
        SqliteServer server
    ) : base(server) { }
}
