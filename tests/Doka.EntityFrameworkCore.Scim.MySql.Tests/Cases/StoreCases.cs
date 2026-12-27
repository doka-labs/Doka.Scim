namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlEfScimStoreTests : EfScimStoreSpecification<MySqlServer>
{
    public MySqlEfScimStoreTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimGrantedResourceTests : ScimGrantedResourceSpecification<MySqlServer>
{
    public MySqlScimGrantedResourceTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimPrivateGeneratedChildTests : ScimPrivateGeneratedChildSpecification<MySqlServer>
{
    public MySqlScimPrivateGeneratedChildTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimResourceServiceTests : ScimResourceServiceSpecification<MySqlServer>
{
    public MySqlScimResourceServiceTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimServerGeneratedReplacementTests : ScimServerGeneratedReplacementSpecification<MySqlServer>
{
    public MySqlScimServerGeneratedReplacementTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimStoreIntegrationTests : ScimStoreIntegrationSpecification<MySqlServer>
{
    public MySqlScimStoreIntegrationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimUniquePolicyTests : ScimUniquePolicySpecification<MySqlServer>
{
    public MySqlScimUniquePolicyTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimHostTests : ScimHostSpecification<MySqlServer>
{
    public MySqlScimHostTests(
        MySqlServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class MySqlScimSubjectRegistrationTests : ScimSubjectRegistrationSpecification<MySqlServer>
{
    public MySqlScimSubjectRegistrationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimCollectionBindingTests : ScimCollectionBindingSpecification<MySqlServer>
{
    public MySqlScimCollectionBindingTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimCaseDistinctResourceTypesTests : ScimCaseDistinctResourceTypesSpecification<MySqlServer>
{
    public MySqlScimCaseDistinctResourceTypesTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimRestOperationTests : ScimRestOperationSpecification<MySqlServer>
{
    public MySqlScimRestOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimChannelEqualValueTests : ScimChannelEqualValueSpecification<MySqlServer>
{
    public MySqlScimChannelEqualValueTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimChannelRankTests : ScimChannelRankSpecification<MySqlServer>
{
    public MySqlScimChannelRankTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimChannelVersionTests : ScimChannelVersionSpecification<MySqlServer>
{
    public MySqlScimChannelVersionTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimChannelTypeValueTests : ScimChannelTypeValueSpecification<MySqlServer>
{
    public MySqlScimChannelTypeValueTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimResourceOperationTests : ScimResourceOperationSpecification<MySqlServer>
{
    public MySqlScimResourceOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimChannelOperationTests : ScimChannelOperationSpecification<MySqlServer>
{
    public MySqlScimChannelOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimBulkOperationTests : ScimBulkOperationSpecification<MySqlServer>
{
    public MySqlScimBulkOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimSetDeliveryOperationTests : ScimSetDeliveryOperationSpecification<MySqlServer>
{
    public MySqlScimSetDeliveryOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimDiscoveryOperationTests : ScimDiscoveryOperationSpecification<MySqlServer>
{
    public MySqlScimDiscoveryOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimAsyncOperationTests : ScimAsyncOperationSpecification<MySqlServer>
{
    public MySqlScimAsyncOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimSearchOperationTests : ScimSearchOperationSpecification<MySqlServer>
{
    public MySqlScimSearchOperationTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimStoreReadRetryTests : ScimStoreReadRetrySpecification<MySqlServer>
{
    public MySqlScimStoreReadRetryTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimOperationBudgetTests : ScimOperationBudgetConcurrentWriteSpecification<MySqlServer>
{
    public MySqlScimOperationBudgetTests(
        MySqlServer server
    ) : base(server) { }
}

public sealed class MySqlScimStoreLayoutTests : ScimStoreLayoutSpecification<MySqlServer>
{
    public MySqlScimStoreLayoutTests(
        MySqlServer server
    ) : base(server) { }
}
