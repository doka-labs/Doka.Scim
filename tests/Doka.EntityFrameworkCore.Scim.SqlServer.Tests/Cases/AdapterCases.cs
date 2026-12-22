namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerScimGenerationAdvanceTests : ScimGenerationAdvanceSpecification<SqlServerServer>
{
    public SqlServerScimGenerationAdvanceTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimSingleComplexCountTests : ScimSingleComplexCountSpecification<SqlServerServer>
{
    public SqlServerScimSingleComplexCountTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimCircularBulkTests : ScimCircularBulkSpecification<SqlServerServer>
{
    public SqlServerScimCircularBulkTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimIdAllocationTests : ScimIdAllocationSpecification<SqlServerServer>
{
    public SqlServerScimIdAllocationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAllocatedIdIntegrationTests : ScimAllocatedIdIntegrationSpecification<SqlServerServer>
{
    public SqlServerScimAllocatedIdIntegrationTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimBinaryExtensionTests : ScimBinaryExtensionSpecification<SqlServerServer>
{
    public SqlServerScimBinaryExtensionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimEscapedMembershipTests : ScimEscapedMembershipSpecification<SqlServerServer>
{
    public SqlServerScimEscapedMembershipTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimPushOrderingTests : ScimPushOrderingSpecification<SqlServerServer>
{
    public SqlServerScimPushOrderingTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimSharedSearchRateTests : ScimSharedSearchRateSpecification<SqlServerServer>
{
    public SqlServerScimSharedSearchRateTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimCoupledLifecycleTests : ScimCoupledLifecycleSpecification<SqlServerServer>
{
    public SqlServerScimCoupledLifecycleTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimAsyncRetentionTests : ScimAsyncRetentionSpecification<SqlServerServer>
{
    public SqlServerScimAsyncRetentionTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimManagerDisplayGrantTests : ScimManagerDisplayGrantSpecification<SqlServerServer>
{
    public SqlServerScimManagerDisplayGrantTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimLivePageTests : ScimLivePageSpecification<SqlServerServer>
{
    public SqlServerScimLivePageTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimLiveCursorTests : ScimLiveCursorSpecification<SqlServerServer>
{
    public SqlServerScimLiveCursorTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimDeviceDeleteTransportTests : ScimDeviceDeleteTransportSpecification<SqlServerServer>
{
    public SqlServerScimDeviceDeleteTransportTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimConcurrentMembershipTests : ScimConcurrentMembershipSpecification<SqlServerServer>
{
    public SqlServerScimConcurrentMembershipTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimCustomValuePathTests : ScimCustomValuePathSpecification<SqlServerServer>
{
    public SqlServerScimCustomValuePathTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimSearchCaseTests : ScimSearchCaseSpecification<SqlServerServer>
{
    public SqlServerScimSearchCaseTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimTextOrderTests : ScimTextOrderSpecification<SqlServerServer>
{
    public SqlServerScimTextOrderTests(
        SqlServerServer server
    ) : base(server) { }
}

public sealed class SqlServerScimTextOrderConcurrentWriteTests
    : ScimTextOrderConcurrentWriteSpecification<SqlServerServer>
{
    public SqlServerScimTextOrderConcurrentWriteTests(
        SqlServerServer server
    ) : base(server) { }
}
