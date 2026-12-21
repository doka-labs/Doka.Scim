namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimIdentitySearchTests : ScimIdentitySearchSpecification<SqlServerServer>
{
    public SqlServerScimIdentitySearchTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class
    SqlServerScimManagerDisplayVersionStorageTests : ScimManagerDisplayVersionStorageSpecification<SqlServerServer>
{
    public SqlServerScimManagerDisplayVersionStorageTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimSingleComplexSearchTests : ScimSingleComplexSearchSpecification<SqlServerServer>
{
    public SqlServerScimSingleComplexSearchTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimRelationalHashTests : ScimRelationalHashSpecification<SqlServerServer>
{
    public SqlServerScimRelationalHashTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimManagerDisplaySortTests : ScimManagerDisplaySortSpecification<SqlServerServer>
{
    public SqlServerScimManagerDisplaySortTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimRootSearchTests : ScimRootSearchConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimRootSearchTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimMembershipReferenceTests : ScimMembershipReferenceSpecification<SqlServerServer>
{
    public SqlServerScimMembershipReferenceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimFilterEquivalenceTests : ScimFilterEquivalenceSpecification<SqlServerServer>
{
    public SqlServerScimFilterEquivalenceTests(
        SqlServerServer server
    ) : base(server) { }
}
