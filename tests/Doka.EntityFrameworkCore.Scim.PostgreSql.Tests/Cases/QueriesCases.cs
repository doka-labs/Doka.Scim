namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlScimIdentitySearchTests : ScimIdentitySearchSpecification<PostgreSqlServer>
{
    public PostgreSqlScimIdentitySearchTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimManagerDisplayVersionStorageTests : ScimManagerDisplayVersionStorageSpecification<PostgreSqlServer>
{
    public PostgreSqlScimManagerDisplayVersionStorageTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimSingleComplexSearchTests : ScimSingleComplexSearchSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSingleComplexSearchTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimRelationalHashTests : ScimRelationalHashSpecification<PostgreSqlServer>
{
    public PostgreSqlScimRelationalHashTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimManagerDisplaySortTests : ScimManagerDisplaySortSpecification<PostgreSqlServer>
{
    public PostgreSqlScimManagerDisplaySortTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimRootSearchTests : ScimRootSearchConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimRootSearchTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimMembershipReferenceTests : ScimMembershipReferenceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimMembershipReferenceTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimFilterEquivalenceTests : ScimFilterEquivalenceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimFilterEquivalenceTests(
        PostgreSqlServer server
    ) : base(server) { }
}
