using System.Runtime.CompilerServices;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Search;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private static ScimResourceTypeDefinition PasswordDiagnosticEmployee { get; } =
        new("Employee", "/Employees", ScimIdentitySchemas.User);

    [Fact]
    public async Task InspectAsync_SnapshotCallerOnConfiguredBindings_ReportsOnlyTheGrantedFeatures()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartConfiguredBindingsHostAsync(cancellationToken);

        // Act
        var rows = await ScimSearchHosting.InspectAsync(
            host.App.Services,
            HostingCaller("snapshot"),
            UserAndGroupCatalog(),
            cancellationToken);

        // Assert
        Assert.Contains(rows, item => item is { Feature: "search.root", State: ScimFeatureState.Active });
        Assert.Contains(
            rows,
            item => item is
            {
                Feature: "search.collection.User.cursor",
                State: ScimFeatureState.ExplicitlyDisabled,
            });

        Assert.DoesNotContain(rows, item => item.Feature.Contains("Group", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ValidateAsync_SnapshotCallerOnConfiguredBindings_Succeeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartConfiguredBindingsHostAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimSearchHosting.ValidateAsync(
            host.App.Services,
            HostingCaller("snapshot"),
            UserAndGroupCatalog(),
            cancellationToken));

        // Assert
        Assert.Null(failure);
    }

    [Theory]
    [InlineData("?startIndex=1")]
    [InlineData("Users?startIndex=1")]
    public async Task Get_SnapshotCallerOnConfiguredBindings_ReturnsOk(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartConfiguredBindingsHostAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(path, "snapshot", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task InspectAsync_ForbiddenCallerOnConfiguredBindings_ReportsNoFeatures()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartConfiguredBindingsHostAsync(cancellationToken);

        // Act
        var rows = await ScimSearchHosting.InspectAsync(
            host.App.Services,
            HostingCaller("forbidden"),
            UserAndGroupCatalog(),
            cancellationToken);

        // Assert
        Assert.Empty(rows);
    }

    [Fact]
    public async Task ValidateAsync_CallerGrantedTheMissingIdentitySearch_ThrowsWithADiagnostic()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartConfiguredBindingsHostAsync(cancellationToken);

        // Act
        var failureFailure = await Record.ExceptionAsync(() => ScimSearchHosting.ValidateAsync(
            host.App.Services,
            HostingCaller("cap-wire"),
            UserAndGroupCatalog(),
            cancellationToken));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(failureFailure);
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(failure.Data[typeof(ScimFeatureDiagnostic)]);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains(nameof(IScimIdentitySearch), diagnostic.Reason, StringComparison.Ordinal);
        Assert.NotEmpty(Assert.IsType<string>(diagnostic.Remedy, exactMatch: false));
    }

    [Fact]
    public async Task Get_CallerGrantedTheMissingIdentitySearch_ReturnsServiceUnavailableWithoutTheServiceName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartConfiguredBindingsHostAsync(cancellationToken);

        // Act
        using var denied = await host.SendAsync("Users?filter=(", "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
        Assert.DoesNotContain(
            nameof(IScimIdentitySearch),
            await denied.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InspectAsync_ExplicitCursorDefaultWithoutCursorServices_ReportsTheMissingStore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .GrantDefault = ScimPaginationMethod.Cursor;

        // Act
        var rows = await ScimSearchHosting.InspectAsync(
            host.App.Services,
            HostingCaller("cap-wire"),
            UserCatalog(),
            cancellationToken);

        // Assert
        var collection = Assert.Single(rows, row => row.Feature == "search.collection.User");
        Assert.Equal(ScimFeatureState.MissingPrerequisite, collection.State);
        Assert.Contains(nameof(IScimCursorStateStore), collection.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ExplicitCursorDefaultWithoutCursorServices_ReturnsAScimServiceUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .GrantDefault = ScimPaginationMethod.Cursor;

        // Act
        using var defaultPage = await host.SendAsync("Users", "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, defaultPage.StatusCode);
        Assert.Equal("application/scim+json", defaultPage.Content.Headers.ContentType?.MediaType);
    }

    // WHY: Refuse, clear the cursor default and request again form one sequence; the contract is that a refused
    // default page is not remembered once the grant no longer selects the unavailable cursor method.
    [Fact]
    public async Task Get_CursorDefaultClearedAfterARefusal_ReturnsTheDefaultPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);
        var policies = host.App.Services.GetRequiredService<FixturePolicies>();
        policies.GrantDefault = ScimPaginationMethod.Cursor;

        // Act
        using var refused = await host.SendAsync("Users", "cap-wire", cancellationToken);
        policies.GrantDefault = null;
        using var repaired = await host.SendAsync("Users", "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repaired.StatusCode);
    }

    [Fact]
    public async Task InspectAsync_MissingCursorStoreWithIndexSearch_ReportsOnlyTheCursorFeature()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);

        // Act
        var rows = await ScimSearchHosting.InspectAsync(
            host.App.Services,
            HostingCaller("cap-wire"),
            UserCatalog(),
            cancellationToken);

        // Assert
        var cursor = Assert.Single(rows, row => row.State == ScimFeatureState.MissingPrerequisite);
        Assert.Equal("search.collection.User.cursor", cursor.Feature);
        Assert.Contains(nameof(IScimCursorStateStore), cursor.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Users?startIndex=1")]
    [InlineData("Users")]
    public async Task Get_MissingCursorStoreAndAnIndexRequest_ReturnsThePage(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(path, "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Get_MissingCursorStoreAndACursorRequest_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync("Users?cursor=", "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task ServiceProviderConfig_MissingCursorStore_PublishesOnlyIndexPagination()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);

        // Act
        using var discovery = await host.SendAsync("ServiceProviderConfig", "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var document = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(cancellationToken));
        var paging = document.RootElement.GetProperty("pagination");
        Assert.False(
            paging
                .GetProperty("cursor")
                .GetBoolean());

        Assert.True(
            paging
                .GetProperty("index")
                .GetBoolean());
    }

    [Fact]
    public async Task InspectAsync_MissingCursorStoreWithoutServiceIndex_ReportsTheCollectionAndRootSearch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .ServiceIndex = false;

        // Act
        var cursorOnly = await ScimSearchHosting.InspectAsync(
            host.App.Services,
            HostingCaller("cap-wire"),
            UserCatalog(),
            cancellationToken);

        // Assert
        foreach (var feature in new[] { "search.collection.User", "search.root" })
        {
            var diagnostic = Assert.Single(cursorOnly, row => row.Feature == feature);
            Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
            Assert.Contains(nameof(IScimCursorStateStore), diagnostic.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Get_RootSearchWithoutCursorStoreOrServiceIndex_ReturnsServiceUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .ServiceIndex = false;

        // Act
        using var rootCursorOnly = await host.SendAsync("", "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rootCursorOnly.StatusCode);
    }

    [Fact]
    public async Task Get_OffsetRequestWithAnUnissuedCursorParameterAndNoCursorStore_ReturnsTheOffsetPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutCursorStoreAsync(cancellationToken);
        var policies = host.App.Services.GetRequiredService<FixturePolicies>();
        policies.UserHasCursor = false;
        policies.Mixed = ScimPaginationMethod.Offset;

        // Act
        using var response = await host.SendAsync("Users?startIndex=1&cursor=unrelated", "cap-wire", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task InspectAsync_MissingDeviceRevisionAndMultiResourceSearch_ReportsTheAffectedRoutesOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var catalog = UserAndDeviceCatalog();
        await using var host = await StartWithoutDeviceStoresAsync(catalog, cancellationToken);

        // Act
        var result = await ScimSearchHosting.InspectAsync(
            host.App.Services,
            HostingCaller("all"),
            catalog,
            cancellationToken);

        // Assert
        var root = Assert.Single(result, item => item.Feature == "search.root");
        Assert.Equal(ScimFeatureState.MissingPrerequisite, root.State);
        Assert.Contains(nameof(IScimMultiResourceSearch), root.Reason, StringComparison.Ordinal);
        Assert.Contains(nameof(IScimDeviceGrantRevision), root.Reason, StringComparison.Ordinal);
        var device = Assert.Single(result, item => item.Feature == "search.collection.Device");
        Assert.Contains(nameof(IScimDeviceGrantRevision), device.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(IScimMultiResourceSearch), device.Reason, StringComparison.Ordinal);
        Assert.Contains(result, item => item is { Feature: "search.collection.User", State: ScimFeatureState.Active });
    }

    [Fact]
    public async Task Get_MissingDeviceRevisionAndAnotherType_ReturnsThePage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutDeviceStoresAsync(UserAndDeviceCatalog(), cancellationToken);

        // Act
        using var response = await host.SendAsync("Users?startIndex=1", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Devices?startIndex=1")]
    [InlineData("?startIndex=1")]
    public async Task Get_MissingDeviceRevisionAndAnAffectedRoute_Returns503(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithoutDeviceStoresAsync(UserAndDeviceCatalog(), cancellationToken);

        // Act
        using var response = await host.SendAsync(path, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InspectPasswordEquality_ComparisonPolicyPresentOrMissing_ReportsOnlyAMissingPolicy(
        bool hasPolicy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var calls = new StrongBox<int>();
        await using var host = await StartPasswordPolicyHostAsync(hasPolicy, calls, cancellationToken);

        // Act
        var missing = ScimSearchHosting.InspectPasswordEquality(host.App.Services);

        // Assert
        Assert.Equal(!hasPolicy, missing.Any(item => item.Feature == "ComparisonAuthorization"));
        Assert.DoesNotContain(missing, item => item.Feature == "CandidateAdmission");
        Assert.Equal(0, calls.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostSearch_PasswordComparisonDeniedOrWithoutPolicy_Returns400AfterAskingAnExistingPolicy(
        bool hasPolicy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var calls = new StrongBox<int>();
        await using var host = await StartPasswordPolicyHostAsync(hasPolicy, calls, cancellationToken);

        // Act
        using var response = await host.SendAsync("Users/.search", "all", PasswordEqualitySearch(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalidFilter", (string?)(await BodyAsync(response, cancellationToken))["scimType"]);
        Assert.Equal(hasPolicy, calls.Value > 0);
    }

    [Theory]
    [InlineData(ScimPasswordBudgetOrder.Atomic, false)]
    [InlineData(ScimPasswordBudgetOrder.SearchFirst, false)]
    [InlineData(ScimPasswordBudgetOrder.CandidatesFirst, true)]
    [InlineData(ScimPasswordBudgetOrder.SearchFirst, true)]
    public async Task InspectPasswordEquality_GatewayAdmission_AccountsForTheLocalCandidateBudget(
        ScimPasswordBudgetOrder order,
        bool hasStore
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = new ScimSearchHttpTests();
        var calls = 0;
        await host.StartAsync(
            new SearchHostOptions
            {
                ConfigureServices = services =>
                {
                    if (!hasStore)
                    {
                        services.RemoveAll<IScimSearchRateStorage>();
                    }

                    services.AddScimSearchRate(
                        new ScimSearchRateOptions
                        {
                            CanComparePassword = _ => true,
                            GatewayAdmission = (_, _, _) =>
                            {
                                calls++;

                                return Task.FromResult(true);
                            },
                            CandidateOrder = order,
                        });
                },
            },
            cancellationToken);

        // Act
        var rows = ScimSearchHosting.InspectPasswordEquality(host.App.Services);

        // Assert
        Assert.Equal(
            !hasStore,
            rows.Any(item => item.Reason.Contains(nameof(IScimSearchRateStorage), StringComparison.Ordinal)));

        Assert.Equal(
            order != ScimPasswordBudgetOrder.SearchFirst,
            rows.Any(item => item.Reason.Contains("SearchFirst", StringComparison.Ordinal)));

        Assert.Contains(rows, item => item.Feature == "ConfidentialComparisonIndex");
        Assert.Equal(0, calls);
    }

    // WHY: The same caller inspects twice; the contract is that a repeated inspection reports the same scoped
    // password diagnostics instead of a result changed by the first inspection.
    [Fact]
    public async Task InspectAsync_RepeatedForAComparisonCaller_ReportsTheMissingIndexForTheAuthorizedTypesOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var catalog = PasswordDiagnosticCatalog();
        await using var host = await StartPasswordDiagnosticHostAsync(
            catalog,
            new DiagnosticCommands(),
            cancellationToken);

        var services = host.App.Services;

        // Act
        var first = await ScimSearchHosting.InspectAsync(services, HostingCaller("all"), catalog, cancellationToken);
        var second = await ScimSearchHosting.InspectAsync(services, HostingCaller("all"), catalog, cancellationToken);

        // Assert
        AssertPasswordEqualityDiagnostics(first);
        AssertPasswordEqualityDiagnostics(second);
    }

    [Theory]
    [InlineData("forbidden")]
    [InlineData("ordinary")]
    public async Task InspectAsync_CallerWithoutComparisonRight_ReportsNoPasswordEquality(
        string caller
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var catalog = PasswordDiagnosticCatalog();
        await using var host = await StartPasswordDiagnosticHostAsync(
            catalog,
            new DiagnosticCommands(),
            cancellationToken);

        // Act
        var rows = await ScimSearchHosting.InspectAsync(
            host.App.Services,
            HostingCaller(caller),
            catalog,
            cancellationToken);

        // Assert
        Assert.DoesNotContain(rows, item => item.Feature.EndsWith(".password.eq", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InspectAndValidateAsync_PasswordDiagnosticsForEveryCaller_IssueNoDatabaseCommand()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var catalog = PasswordDiagnosticCatalog();
        var commands = new DiagnosticCommands();
        await using var host = await StartPasswordDiagnosticHostAsync(catalog, commands, cancellationToken);
        var services = host.App.Services;
        var before = commands.Count;

        // Act
        foreach (var caller in new[] { "all", "forbidden", "ordinary" })
        {
            await ScimSearchHosting.InspectAsync(services, HostingCaller(caller), catalog, cancellationToken);
        }

        await ScimSearchHosting.ValidateAsync(services, HostingCaller("all"), catalog, cancellationToken);

        // Assert
        Assert.Equal(before, commands.Count);
    }

    [Fact]
    public async Task Get_IndexSearchWithPasswordDiagnostics_ReturnsOk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var catalog = PasswordDiagnosticCatalog();
        await using var host = await StartPasswordDiagnosticHostAsync(
            catalog,
            new DiagnosticCommands(),
            cancellationToken);

        // Act
        using var search = await host.SendAsync("Users?startIndex=1", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
    }

    // WHY: The refused comparison precedes two local admissions; the contract is that the refusal consumes no
    // candidate capacity, so exactly one local admission still fits into the aggregate budget afterwards.
    [Theory]
    [InlineData("Users/.search")]
    [InlineData(".search")]
    public async Task PostSearch_PasswordEqualityWithoutComparisonIndex_ReturnsInvalidFilterAndKeepsCapacity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var catalog = PasswordDiagnosticCatalog();
        await using var host = await StartPasswordDiagnosticHostAsync(
            catalog,
            new DiagnosticCommands(),
            cancellationToken);

        await using var lifetime = host.App.Services.CreateAsyncScope();
        var admission = lifetime.ServiceProvider.GetRequiredService<IScimPasswordCandidateAdmission>();
        var localScope = new ScimProvisioningScope("tenant", "source", "all").WithReferenceCatalog(catalog);

        // Act
        using var comparison = await host.SendAsync(target, "all", PasswordEqualitySearch(), cancellationToken);
        await admission.AdmitLocalAsync(localScope, 1, cancellationToken);
        var exhaustedFailure =
            await Record.ExceptionAsync(() => admission.AdmitLocalAsync(localScope, 1, cancellationToken));

        // Assert
        var exhausted = Assert.IsType<ScimProtocolException>(exhaustedFailure);
        Assert.Equal(HttpStatusCode.BadRequest, comparison.StatusCode);
        Assert.Equal("invalidFilter", (string?)(await BodyAsync(comparison, cancellationToken))["scimType"]);

        Assert.Equal(429, exhausted.Status);
    }

    private static ClaimsPrincipal HostingCaller(
        string id
    ) => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, id)], "local"));

    private static ScimResourceCatalog UserCatalog() => new([ScimIdentityResourceTypes.User]);

    private static ScimResourceCatalog UserAndGroupCatalog()
        => new([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

    private static ScimResourceCatalog UserAndDeviceCatalog()
        => new([ScimIdentityResourceTypes.User, ScimDeviceResourceTypes.Device]);

    private static ScimResourceCatalog PasswordDiagnosticCatalog() => new(
        [ScimIdentityResourceTypes.User, PasswordDiagnosticEmployee, ScimIdentityResourceTypes.Group]);

    private static JsonObject PasswordEqualitySearch() => new()
    {
        ["schemas"] = new JsonArray(SearchSchema),
        ["filter"] = "password eq \"synthetic\"",
        ["count"] = 0,
    };

    private static async Task<ScimSearchHttpTests> StartConfiguredBindingsHostAsync(
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ConfigureServices = services =>
                {
                    services.RemoveAll<IScimIdentitySearch>();
                    services.RemoveAll<IScimMultiResourceSearch>();
                    services.RemoveAll<IScimSearchRateStorage>();
                    services.RemoveAll<IScimCursorStateStore>();
                    services.AddSingleton(
                        new ScimSearchRateOptions { GatewayAdmission = (_, _, _) => Task.FromResult(true) });
                },
            },
            cancellationToken);

        var policies = host.App.Services.GetRequiredService<FixturePolicies>();
        policies.View = new EmptyHostView();
        policies.UserHasCursor = false;

        return host;
    }

    private static async Task<ScimSearchHttpTests> StartWithoutCursorStoreAsync(
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions { ConfigureServices = services => services.RemoveAll<IScimCursorStateStore>() },
            cancellationToken);

        return host;
    }

    private static async Task<ScimSearchHttpTests> StartWithoutDeviceStoresAsync(
        ScimResourceCatalog catalog,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes = [.. catalog.ResourceTypes],
                ConfigureServices = services =>
                {
                    services.RemoveAll<IScimDeviceGrantRevision>();
                    services.RemoveAll<IScimMultiResourceSearch>();
                },
            },
            cancellationToken);

        return host;
    }

    private static async Task<ScimSearchHttpTests> StartPasswordPolicyHostAsync(
        bool hasPolicy,
        StrongBox<int> calls,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ConfigureServices = services => services.AddScimSearchRate(
                    new ScimSearchRateOptions
                    {
                        CanComparePassword = hasPolicy
                            ? _ =>
                            {
                                calls.Value++;

                                return false;
                            }
                            : null,
                    }),
            },
            cancellationToken);

        return host;
    }

    private static async Task<ScimSearchHttpTests> StartPasswordDiagnosticHostAsync(
        ScimResourceCatalog catalog,
        DiagnosticCommands commands,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes = [.. catalog.ResourceTypes],
                ConfigureServices = services =>
                {
                    services.ConfigureDbContext<HostContext>(options => options.AddInterceptors(commands));
                    services.AddScimSearchRate(
                        new ScimSearchRateOptions
                        {
                            CanComparePassword = scope => scope.ActorId == "all"
                                && scope.MembershipTypes.Contains(PasswordDiagnosticEmployee),
                            CandidateAggregate = new ScimSearchRateBudget(2, 1, TimeSpan.FromDays(1)),
                        });
                },
            },
            cancellationToken);

        return host;
    }

    private static void AssertPasswordEqualityDiagnostics(
        IReadOnlyCollection<ScimFeatureDiagnostic> rows
    )
    {
        foreach (var type in new[] { "User", "Employee" })
        {
            Assert.Contains(
                rows,
                item => item.Feature == $"search.collection.{type}" && item.State == ScimFeatureState.Active);

            var diagnostic = Assert.Single(rows, item => item.Feature == $"search.collection.{type}.password.eq");
            Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
            Assert.Contains("comparison index", diagnostic.Reason, StringComparison.Ordinal);
            Assert.NotEmpty(Assert.IsType<string>(diagnostic.Remedy, exactMatch: false));
        }

        Assert.DoesNotContain(rows, item => item.Feature == "search.collection.Group.password.eq");
    }

    private sealed class DiagnosticCommands : DbCommandInterceptor
    {
        internal int Count;

        public override InterceptionResult<DbCommand> CommandCreating(
            CommandCorrelatedEventData eventData,
            InterceptionResult<DbCommand> result
        )
        {
            Interlocked.Increment(ref Count);

            return result;
        }
    }

    private sealed class EmptyHostView : IScimSearchConsistency
    {
        public string ContractId => "configured-host-view";

        public Task<ScimIdentityPage> SearchAsync(
            ScimIdentitySearchRequest request,
            CancellationToken cancellationToken
        ) => Task.FromResult(new ScimIdentityPage([], 0, null, Snapshots: [], Positions: []));

        public Task<ScimIdentityPage> SearchAsync(
            IReadOnlyList<ScimIdentitySearchRequest> requests,
            CancellationToken cancellationToken
        ) => SearchAsync(requests[0], cancellationToken);
    }
}
