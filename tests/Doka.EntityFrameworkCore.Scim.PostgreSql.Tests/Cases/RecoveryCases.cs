namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimManagementRecoveryTests : ScimManagementRecoverySpecification<PostgreSqlServer>
{
    public PostgreSqlScimManagementRecoveryTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimCompletionCredentialTests : ScimCompletionCredentialSpecification<PostgreSqlServer>
{
    public PostgreSqlScimCompletionCredentialTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimResumeTests : ScimResumeSpecification<PostgreSqlServer>
{
    public PostgreSqlScimResumeTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAsyncClaimTests : ScimAsyncClaimSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAsyncClaimTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAsyncOrderTests : ScimAsyncOrderSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAsyncOrderTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAsyncRetryTests : ScimAsyncRetrySpecification<PostgreSqlServer>
{
    public PostgreSqlScimAsyncRetryTests(
        PostgreSqlServer server
    ) : base(server) { }
}
