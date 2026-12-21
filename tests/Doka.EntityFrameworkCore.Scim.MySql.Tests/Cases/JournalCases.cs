namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimJournalTests : ScimJournalSpecification<MySqlServer>
{
    public MySqlScimJournalTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimWriteConfirmationTests : ScimWriteConfirmationSpecification<MySqlServer>
{
    public MySqlScimWriteConfirmationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimJournalReadTests : ScimJournalReadSpecification<MySqlServer>
{
    public MySqlScimJournalReadTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimJournalRetentionTests : ScimJournalRetentionSpecification<MySqlServer>
{
    public MySqlScimJournalRetentionTests(
        MySqlServer server
    ) : base(server) { }
}
