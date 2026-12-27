namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimManagementRecoveryTests : ScimManagementRecoverySpecification<SqlServerServer>
{
    public SqlServerScimManagementRecoveryTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimCompletionCredentialTests : ScimCompletionCredentialSpecification<SqlServerServer>
{
    public SqlServerScimCompletionCredentialTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimResumeTests : ScimResumeSpecification<SqlServerServer>
{
    public SqlServerScimResumeTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAsyncClaimTests : ScimAsyncClaimSpecification<SqlServerServer>
{
    public SqlServerScimAsyncClaimTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAsyncOrderTests : ScimAsyncOrderSpecification<SqlServerServer>
{
    public SqlServerScimAsyncOrderTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAsyncRetryTests : ScimAsyncRetrySpecification<SqlServerServer>
{
    public SqlServerScimAsyncRetryTests(
        SqlServerServer server
    ) : base(server) { }
}
