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
