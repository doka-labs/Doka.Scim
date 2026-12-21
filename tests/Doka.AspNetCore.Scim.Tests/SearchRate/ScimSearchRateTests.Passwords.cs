using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_PasswordComparisonUnderTheDefaultPolicy_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(new ScimSearchRateOptions(), cancellationToken);

        // Act
        var reply = await PostAsync(client, "Users/.search", "one", RawSyntheticSearch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterADeniedPasswordComparison_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(new ScimSearchRateOptions(), cancellationToken);
        await PostAsync(client, "Users/.search", "one", RawSyntheticSearch, cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "one", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task SearchAsync_PasswordComparisonUnderTheDefaultPolicyWithFullFieldAccess_Throws403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(new ScimSearchRateOptions(), cancellationToken);
        await PostAsync(client, "Users/.search", "one", RawSyntheticSearch, cancellationToken);
        await GetAsync(client, Users, "one", cancellationToken);
        await using var di = _apps[0]
            .Services
            .CreateAsyncScope();

        var search = di.ServiceProvider.GetRequiredService<IScimIdentitySearch>();
        var parsed = ScimFilterParser.TryParse(PasswordFilter, out var filter, out _);
        var request = LocalSearch("one", ScimIdentityResourceTypes.User, filter, (_, _) => true);

        // Act
        var error = await Record.ExceptionAsync(() => search.SearchAsync(request, cancellationToken));

        // Assert
        Assert.True(parsed);
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task Search_PasswordFieldGrantWithdrawnAfterTheQuotaCommitted_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var faults = new FaultSwitch { AfterExchange = () => _access.PasswordFieldVisible = false };
        var client = await StartAsync(
            UserPasswordGrantPolicy(),
            services => ReplaceStore(services, faults),
            cancellationToken);

        // Act
        var reply = await PostAsync(client, ".search", "one", RawSyntheticSearch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Fact]
    public async Task Search_RootPasswordComparisonWithTheUserGrantWhenGroupsComeFirst_Returns503AfterAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _access.PasswordFieldVisible = true;
        var client = await StartAsync(UserPasswordGrantPolicy(), null, false, true, cancellationToken);

        // Act
        var reply = await PostAsync(client, ".search", "one", RawSyntheticSearch, cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    [Fact]
    public async Task Search_RootPasswordComparisonWithOnlyTheGroupGrantWhenGroupsComeFirst_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _access.PasswordFieldVisible = false;
        var client = await StartAsync(UserPasswordGrantPolicy(), null, false, true, cancellationToken);

        // Act
        var reply = await PostAsync(client, ".search", "one", RawSyntheticSearch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Fact]
    public async Task SearchAsync_RootSearchWithOneUserScopeLackingThePasswordGrant_Throws403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var root = await StartLocalRootSearchAsync(cancellationToken);

        // Act
        var error = await root.AttemptAsync(root.MixedGrants, cancellationToken);

        // Assert
        Assert.True(root.Parsed);
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task SearchAsync_RootSearchWithEveryUserScopeGranted_Throws503AfterChargingTheCandidate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var root = await StartLocalRootSearchAsync(cancellationToken);
        await root.AttemptAsync(root.MixedGrants, cancellationToken);

        // Act
        var error = await root.AttemptAsync(root.UserGrants, cancellationToken);

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task SearchAsync_RootSearchAfterTheSingleCandidateUnitWasCharged_Throws429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var root = await StartLocalRootSearchAsync(cancellationToken);
        await root.AttemptAsync(root.MixedGrants, cancellationToken);
        await root.AttemptAsync(root.UserGrants, cancellationToken);

        // Act
        var error = await root.AttemptAsync(root.SingleUser, cancellationToken);

        // Assert
        Assert.Equal(
            429,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    private static ScimSearchRateOptions UserPasswordGrantPolicy() => new()
    {
        CanComparePassword = scope => scope.CanReadField(ScimIdentityResourceTypes.User.BaseSchema.Id, "password"),
    };

    private async Task<LocalRootSearch> StartLocalRootSearchAsync(
        CancellationToken cancellationToken
    )
    {
        var user = ScimIdentityResourceTypes.User;
        var contractor = new ScimResourceTypeDefinition("Contractor", "/Contractors", user.BaseSchema);
        await StartAsync(
            new ScimSearchRateOptions
            {
                CanComparePassword = scope => scope.CanReadField(user.BaseSchema.Id, "password"),
                CandidateAggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
            },
            cancellationToken);

        var di = _apps[0]
            .Services
            .CreateAsyncScope();

        var parsed = ScimFilterParser.TryParse(PasswordFilter, out var filter, out _);

        ScimIdentitySearchRequest Branch(
            ScimResourceTypeDefinition type,
            bool allowed
        ) => LocalSearch("actor", type, filter, (_, field) => field != "password" || allowed);

        return new LocalRootSearch(
            di,
            di.ServiceProvider.GetRequiredService<IScimMultiResourceSearch>(),
            parsed,
            [Branch(ScimIdentityResourceTypes.Group, true), Branch(user, true), Branch(contractor, false)],
            [Branch(ScimIdentityResourceTypes.Group, false), Branch(user, true), Branch(contractor, true)],
            [Branch(user, true)]);
    }

    private sealed record LocalRootSearch(
        AsyncServiceScope Scope,
        IScimMultiResourceSearch Service,
        bool Parsed,
        ScimIdentitySearchRequest[] MixedGrants,
        ScimIdentitySearchRequest[] UserGrants,
        ScimIdentitySearchRequest[] SingleUser
    ) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Scope.DisposeAsync();

        internal async Task<ScimProtocolException?> AttemptAsync(
            ScimIdentitySearchRequest[] branches,
            CancellationToken cancellationToken
        )
        {
            try
            {
                await Service.SearchAsync(branches, cancellationToken);
                return null;
            }
            catch (ScimProtocolException refused)
            {
                return refused;
            }
        }
    }
}
