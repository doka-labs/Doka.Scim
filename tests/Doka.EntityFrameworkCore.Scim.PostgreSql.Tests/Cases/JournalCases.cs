namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimJournalTests : ScimJournalSpecification<PostgreSqlServer>
{
    public PostgreSqlScimJournalTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimWriteConfirmationTests : ScimWriteConfirmationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimWriteConfirmationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimJournalReadTests : ScimJournalReadSpecification<PostgreSqlServer>
{
    public PostgreSqlScimJournalReadTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimJournalRetentionTests : ScimJournalRetentionSpecification<PostgreSqlServer>
{
    public PostgreSqlScimJournalRetentionTests(
        PostgreSqlServer server
    ) : base(server) { }
}
