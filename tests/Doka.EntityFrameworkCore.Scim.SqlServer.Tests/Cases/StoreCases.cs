namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerEfScimStoreTests : EfScimStoreSpecification<SqlServerServer>
{
    public SqlServerEfScimStoreTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimGrantedResourceTests : ScimGrantedResourceSpecification<SqlServerServer>
{
    public SqlServerScimGrantedResourceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimPrivateGeneratedChildTests : ScimPrivateGeneratedChildSpecification<SqlServerServer>
{
    public SqlServerScimPrivateGeneratedChildTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimResourceServiceTests : ScimResourceServiceSpecification<SqlServerServer>
{
    public SqlServerScimResourceServiceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class
    SqlServerScimServerGeneratedReplacementTests : ScimServerGeneratedReplacementSpecification<SqlServerServer>
{
    public SqlServerScimServerGeneratedReplacementTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimStoreIntegrationTests : ScimStoreIntegrationSpecification<SqlServerServer>
{
    public SqlServerScimStoreIntegrationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimUniquePolicyTests : ScimUniquePolicySpecification<SqlServerServer>
{
    public SqlServerScimUniquePolicyTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimHostTests : ScimHostSpecification<SqlServerServer>
{
    public SqlServerScimHostTests(
        SqlServerServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class SqlServerScimSubjectRegistrationTests : ScimSubjectRegistrationSpecification<SqlServerServer>
{
    public SqlServerScimSubjectRegistrationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimCollectionBindingTests : ScimCollectionBindingSpecification<SqlServerServer>
{
    public SqlServerScimCollectionBindingTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class
    SqlServerScimCaseDistinctResourceTypesTests : ScimCaseDistinctResourceTypesSpecification<SqlServerServer>
{
    public SqlServerScimCaseDistinctResourceTypesTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimChannelEqualValueTests : ScimChannelEqualValueSpecification<SqlServerServer>
{
    public SqlServerScimChannelEqualValueTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimChannelRankTests : ScimChannelRankSpecification<SqlServerServer>
{
    public SqlServerScimChannelRankTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimChannelVersionTests : ScimChannelVersionSpecification<SqlServerServer>
{
    public SqlServerScimChannelVersionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimResourceOperationTests : ScimResourceOperationSpecification<SqlServerServer>
{
    public SqlServerScimResourceOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimChannelOperationTests : ScimChannelOperationSpecification<SqlServerServer>
{
    public SqlServerScimChannelOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimBulkOperationTests : ScimBulkOperationSpecification<SqlServerServer>
{
    public SqlServerScimBulkOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimSetDeliveryOperationTests : ScimSetDeliveryOperationSpecification<SqlServerServer>
{
    public SqlServerScimSetDeliveryOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimDiscoveryOperationTests : ScimDiscoveryOperationSpecification<SqlServerServer>
{
    public SqlServerScimDiscoveryOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAsyncOperationTests : ScimAsyncOperationSpecification<SqlServerServer>
{
    public SqlServerScimAsyncOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimSearchOperationTests : ScimSearchOperationSpecification<SqlServerServer>
{
    public SqlServerScimSearchOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimChannelTypeValueTests : ScimChannelTypeValueSpecification<SqlServerServer>
{
    public SqlServerScimChannelTypeValueTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimRestOperationTests : ScimRestOperationSpecification<SqlServerServer>
{
    public SqlServerScimRestOperationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimStoreReadRetryTests : ScimStoreReadRetrySpecification<SqlServerServer>
{
    public SqlServerScimStoreReadRetryTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimOperationBudgetTests : ScimOperationBudgetConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimOperationBudgetTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimStoreLayoutTests : ScimStoreLayoutSpecification<SqlServerServer>
{
    public SqlServerScimStoreLayoutTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimStoreSchemaTests : ScimStoreSchemaSpecification<SqlServerServer>
{
    public SqlServerScimStoreSchemaTests(
        SqlServerServer server
    ) : base(server) { }
}
