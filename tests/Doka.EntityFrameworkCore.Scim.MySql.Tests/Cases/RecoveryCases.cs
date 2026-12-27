namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimManagementRecoveryTests : ScimManagementRecoverySpecification<MySqlServer>
{
    public MySqlScimManagementRecoveryTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimCompletionCredentialTests : ScimCompletionCredentialSpecification<MySqlServer>
{
    public MySqlScimCompletionCredentialTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimResumeTests : ScimResumeSpecification<MySqlServer>
{
    public MySqlScimResumeTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAsyncClaimTests : ScimAsyncClaimSpecification<MySqlServer>
{
    public MySqlScimAsyncClaimTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAsyncOrderTests : ScimAsyncOrderSpecification<MySqlServer>
{
    public MySqlScimAsyncOrderTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAsyncRetryTests : ScimAsyncRetrySpecification<MySqlServer>
{
    public MySqlScimAsyncRetryTests(
        MySqlServer server
    ) : base(server) { }
}
