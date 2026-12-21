namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimCredentialTests : ScimCredentialSpecification<SqlServerServer>
{
    public SqlServerScimCredentialTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimPassKeyQueryTests : ScimPassKeyQuerySpecification<SqlServerServer>
{
    public SqlServerScimPassKeyQueryTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimIndexKeyEnvelopeTests : ScimIndexKeyEnvelopeSpecification<SqlServerServer>
{
    public SqlServerScimIndexKeyEnvelopeTests(
        SqlServerServer server
    ) : base(server) { }
}
