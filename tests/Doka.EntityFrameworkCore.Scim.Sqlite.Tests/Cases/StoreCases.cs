namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteEfScimStoreTests : EfScimStoreSpecification<SqliteServer>
{
    public SqliteEfScimStoreTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimGrantedResourceTests : ScimGrantedResourceSpecification<SqliteServer>
{
    public SqliteScimGrantedResourceTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimPrivateGeneratedChildTests : ScimPrivateGeneratedChildSpecification<SqliteServer>
{
    public SqliteScimPrivateGeneratedChildTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimResourceServiceTests : ScimResourceServiceSpecification<SqliteServer>
{
    public SqliteScimResourceServiceTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class
    SqliteScimServerGeneratedReplacementTests : ScimServerGeneratedReplacementSpecification<SqliteServer>
{
    public SqliteScimServerGeneratedReplacementTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimStoreIntegrationTests : ScimStoreIntegrationSpecification<SqliteServer>
{
    public SqliteScimStoreIntegrationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimUniquePolicyTests : ScimUniquePolicySpecification<SqliteServer>
{
    public SqliteScimUniquePolicyTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimHostTests : ScimHostSpecification<SqliteServer>
{
    public SqliteScimHostTests(
        SqliteServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class SqliteScimSubjectRegistrationTests : ScimSubjectRegistrationSpecification<SqliteServer>
{
    public SqliteScimSubjectRegistrationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimCollectionBindingTests : ScimCollectionBindingSpecification<SqliteServer>
{
    public SqliteScimCollectionBindingTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimCaseDistinctResourceTypesTests : ScimCaseDistinctResourceTypesSpecification<SqliteServer>
{
    public SqliteScimCaseDistinctResourceTypesTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimResourceOperationTests : ScimResourceOperationSpecification<SqliteServer>
{
    public SqliteScimResourceOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimChannelOperationTests : ScimChannelOperationSpecification<SqliteServer>
{
    public SqliteScimChannelOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimBulkOperationTests : ScimBulkOperationSpecification<SqliteServer>
{
    public SqliteScimBulkOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimSetDeliveryOperationTests : ScimSetDeliveryOperationSpecification<SqliteServer>
{
    public SqliteScimSetDeliveryOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimDiscoveryOperationTests : ScimDiscoveryOperationSpecification<SqliteServer>
{
    public SqliteScimDiscoveryOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimAsyncOperationTests : ScimAsyncOperationSpecification<SqliteServer>
{
    public SqliteScimAsyncOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimSearchOperationTests : ScimSearchOperationSpecification<SqliteServer>
{
    public SqliteScimSearchOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimRestOperationTests : ScimRestOperationSpecification<SqliteServer>
{
    public SqliteScimRestOperationTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimChannelEqualValueTests : ScimChannelEqualValueSpecification<SqliteServer>
{
    public SqliteScimChannelEqualValueTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimChannelRankTests : ScimChannelRankSpecification<SqliteServer>
{
    public SqliteScimChannelRankTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimChannelVersionTests : ScimChannelVersionSpecification<SqliteServer>
{
    public SqliteScimChannelVersionTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimChannelTypeValueTests : ScimChannelTypeValueSpecification<SqliteServer>
{
    public SqliteScimChannelTypeValueTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimStoreReadRetryTests : ScimStoreReadRetrySpecification<SqliteServer>
{
    public SqliteScimStoreReadRetryTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimOperationBudgetTests : ScimOperationBudgetSpecification<SqliteServer>
{
    public SqliteScimOperationBudgetTests(
        SqliteServer server
    ) : base(server) { }
}

public sealed class SqliteScimStoreLayoutTests : ScimStoreLayoutSpecification<SqliteServer>
{
    public SqliteScimStoreLayoutTests(
        SqliteServer server
    ) : base(server) { }
}
