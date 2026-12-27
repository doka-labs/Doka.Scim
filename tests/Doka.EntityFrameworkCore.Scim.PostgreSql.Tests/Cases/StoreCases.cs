namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlEfScimStoreTests : EfScimStoreSpecification<PostgreSqlServer>
{
    public PostgreSqlEfScimStoreTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimGrantedResourceTests : ScimGrantedResourceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimGrantedResourceTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimPrivateGeneratedChildTests : ScimPrivateGeneratedChildSpecification<PostgreSqlServer>
{
    public PostgreSqlScimPrivateGeneratedChildTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimResourceServiceTests : ScimResourceServiceSpecification<PostgreSqlServer>
{
    public PostgreSqlScimResourceServiceTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimServerGeneratedReplacementTests : ScimServerGeneratedReplacementSpecification<PostgreSqlServer>
{
    public PostgreSqlScimServerGeneratedReplacementTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimStoreIntegrationTests : ScimStoreIntegrationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimStoreIntegrationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimUniquePolicyTests : ScimUniquePolicySpecification<PostgreSqlServer>
{
    public PostgreSqlScimUniquePolicyTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimHostTests : ScimHostSpecification<PostgreSqlServer>
{
    public PostgreSqlScimHostTests(
        PostgreSqlServer server,
        ITestOutputHelper output
    ) : base(server, output) { }
}

public sealed class PostgreSqlScimSubjectRegistrationTests : ScimSubjectRegistrationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSubjectRegistrationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimCollectionBindingTests : ScimCollectionBindingSpecification<PostgreSqlServer>
{
    public PostgreSqlScimCollectionBindingTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimCaseDistinctResourceTypesTests : ScimCaseDistinctResourceTypesSpecification<PostgreSqlServer>
{
    public PostgreSqlScimCaseDistinctResourceTypesTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimRestOperationTests : ScimRestOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimRestOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimChannelEqualValueTests : ScimChannelEqualValueSpecification<PostgreSqlServer>
{
    public PostgreSqlScimChannelEqualValueTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimChannelRankTests : ScimChannelRankSpecification<PostgreSqlServer>
{
    public PostgreSqlScimChannelRankTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimChannelVersionTests : ScimChannelVersionSpecification<PostgreSqlServer>
{
    public PostgreSqlScimChannelVersionTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimResourceOperationTests : ScimResourceOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimResourceOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimChannelOperationTests : ScimChannelOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimChannelOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimBulkOperationTests : ScimBulkOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimBulkOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimSetDeliveryOperationTests : ScimSetDeliveryOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSetDeliveryOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimDiscoveryOperationTests : ScimDiscoveryOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimDiscoveryOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimAsyncOperationTests : ScimAsyncOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimAsyncOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimSearchOperationTests : ScimSearchOperationSpecification<PostgreSqlServer>
{
    public PostgreSqlScimSearchOperationTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimChannelTypeValueTests : ScimChannelTypeValueSpecification<PostgreSqlServer>
{
    public PostgreSqlScimChannelTypeValueTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimStoreReadRetryTests : ScimStoreReadRetrySpecification<PostgreSqlServer>
{
    public PostgreSqlScimStoreReadRetryTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class
    PostgreSqlScimOperationBudgetTests : ScimOperationBudgetConcurrentWriteSpecification<PostgreSqlServer>
{
    public PostgreSqlScimOperationBudgetTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimStoreLayoutTests : ScimStoreLayoutSpecification<PostgreSqlServer>
{
    public PostgreSqlScimStoreLayoutTests(
        PostgreSqlServer server
    ) : base(server) { }
}

public sealed class PostgreSqlScimStoreSchemaTests : ScimStoreSchemaSpecification<PostgreSqlServer>
{
    public PostgreSqlScimStoreSchemaTests(
        PostgreSqlServer server
    ) : base(server) { }
}
