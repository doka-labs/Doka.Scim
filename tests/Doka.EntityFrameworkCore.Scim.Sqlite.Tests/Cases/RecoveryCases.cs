namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimManagementRecoveryTests : ScimManagementRecoverySpecification<SqliteServer>
{
    public SqliteScimManagementRecoveryTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimCompletionCredentialTests : ScimCompletionCredentialSpecification<SqliteServer>
{
    public SqliteScimCompletionCredentialTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimResumeTests : ScimResumeSpecification<SqliteServer>
{
    public SqliteScimResumeTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAsyncClaimTests : ScimAsyncClaimSpecification<SqliteServer>
{
    public SqliteScimAsyncClaimTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAsyncOrderTests : ScimAsyncOrderSpecification<SqliteServer>
{
    public SqliteScimAsyncOrderTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAsyncRetryTests : ScimAsyncRetrySpecification<SqliteServer>
{
    public SqliteScimAsyncRetryTests(
        SqliteServer server
    ) : base(server) { }
}
