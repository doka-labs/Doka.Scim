namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimCredentialTests : ScimCredentialSpecification<MySqlServer>
{
    public MySqlScimCredentialTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimPassKeyQueryTests : ScimPassKeyQuerySpecification<MySqlServer>
{
    public MySqlScimPassKeyQueryTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimIndexKeyEnvelopeTests : ScimIndexKeyEnvelopeSpecification<MySqlServer>
{
    public MySqlScimIndexKeyEnvelopeTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimPasswordStoreTests : ScimPasswordStoreSpecification<MySqlServer>
{
    public MySqlScimPasswordStoreTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimFdoTransferTests : ScimFdoTransferSpecification<MySqlServer>
{
    public MySqlScimFdoTransferTests(
        MySqlServer server
    ) : base(server) { }
}
