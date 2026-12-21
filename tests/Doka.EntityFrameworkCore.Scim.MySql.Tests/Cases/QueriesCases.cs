namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlScimIdentitySearchTests : ScimIdentitySearchSpecification<MySqlServer>
{
    public MySqlScimIdentitySearchTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class
    MySqlScimManagerDisplayVersionStorageTests : ScimManagerDisplayVersionStorageSpecification<MySqlServer>
{
    public MySqlScimManagerDisplayVersionStorageTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimSingleComplexSearchTests : ScimSingleComplexSearchSpecification<MySqlServer>
{
    public MySqlScimSingleComplexSearchTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimRelationalHashTests : ScimRelationalHashSpecification<MySqlServer>
{
    public MySqlScimRelationalHashTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimManagerDisplaySortTests : ScimManagerDisplaySortSpecification<MySqlServer>
{
    public MySqlScimManagerDisplaySortTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimRootSearchTests : ScimRootSearchConcurrentWriteSpecification<MySqlServer>
{
    public MySqlScimRootSearchTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimMembershipReferenceTests : ScimMembershipReferenceSpecification<MySqlServer>
{
    public MySqlScimMembershipReferenceTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimFilterEquivalenceTests : ScimFilterEquivalenceSpecification<MySqlServer>
{
    public MySqlScimFilterEquivalenceTests(
        MySqlServer server
    ) : base(server) { }
}
