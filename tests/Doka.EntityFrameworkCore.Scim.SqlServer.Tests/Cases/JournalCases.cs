namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimJournalTests : ScimJournalSpecification<SqlServerServer>
{
    public SqlServerScimJournalTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimWriteConfirmationTests : ScimWriteConfirmationSpecification<SqlServerServer>
{
    public SqlServerScimWriteConfirmationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimJournalReadTests : ScimJournalReadSpecification<SqlServerServer>
{
    public SqlServerScimJournalReadTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimJournalRetentionTests : ScimJournalRetentionSpecification<SqlServerServer>
{
    public SqlServerScimJournalRetentionTests(
        SqlServerServer server
    ) : base(server) { }
}
