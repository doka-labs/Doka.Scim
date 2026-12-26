namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimCredentialTests : ScimCredentialSpecification<PostgreSqlServer>
{
    public PostgreSqlScimCredentialTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimPassKeyQueryTests : ScimPassKeyQuerySpecification<PostgreSqlServer>
{
    public PostgreSqlScimPassKeyQueryTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimIndexKeyEnvelopeTests : ScimIndexKeyEnvelopeSpecification<PostgreSqlServer>
{
    public PostgreSqlScimIndexKeyEnvelopeTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimPasswordStoreTests : ScimPasswordStoreSpecification<PostgreSqlServer>
{
    public PostgreSqlScimPasswordStoreTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimFdoTransferTests : ScimFdoTransferSpecification<PostgreSqlServer>
{
    public PostgreSqlScimFdoTransferTests(
        PostgreSqlServer server
    ) : base(server) { }
}
