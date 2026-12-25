using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.AspNetCore.Scim.Tests.Mappings;

public sealed class ScimAccountStartupTests
{
    [Theory]
    [InlineData("direct", "generation", true)]
    [InlineData("shared", "generation", false)]
    [InlineData("durable", "generation", true)]
    [InlineData("durable", "duplicate account", false)]
    [InlineData("shared", "duplicate profile", true)]
    [InlineData("direct", "missing account", false)]
    public async Task StartAsync_InvalidAccountOrProfileRegistration_ThrowsValidationErrorNamingTheMapping(
        string mode,
        string failure,
        bool profileFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var services = builder.Services;
        var generation = failure == "generation"
            ? 2
            : 1;

        if (profileFirst)
        {
            Profile<One>(services, "tenant", generation);
        }

        if (failure != "missing account")
        {
            Account<One>(services, "tenant", mode);
        }

        if (failure == "duplicate account")
        {
            Account<One>(services, "tenant", "direct");
        }

        if (!profileFirst
            || failure == "duplicate profile")
        {
            Profile<One>(services, "tenant", generation);
        }

        await using var app = builder.Build();
        await using var running = app.StopWhenDisposed();
        app.MapGet("/ready", () => "ready");

        // Act
        var errorFailure = await Record.ExceptionAsync(() => app.StartAsync(cancellationToken));

        // Assert
        var error = Assert.IsType<OptionsValidationException>(errorFailure);
        Assert.False(app.Lifetime.ApplicationStarted.IsCancellationRequested);
        Assert.Contains(failure, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tenant", error.Message, StringComparison.Ordinal);
        Assert.Contains("accounts", error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(One), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GetRequiredService_InvalidMappingInStandaloneContainer_ThrowsValidationErrorNamingTheProfile()
    {
        // Arrange
        var services = new ServiceCollection();
        Account<One>(services, "tenant", "direct");
        Profile<One>(services, "tenant", 2);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable AccessToDisposedClosure
        var failureFailure = Record.Exception(()
            => scope.ServiceProvider.GetRequiredService<IScimResourceMapping<One>>());

        // ReSharper restore AccessToDisposedClosure

        // Assert
        var failure = Assert.IsType<OptionsValidationException>(failureFailure);
        Assert.Contains("customer-profile", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_IndependentContextAndTenantMappings_ServesHttp()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        Profile<One>(builder.Services, "shared-name", 1);
        Account<Two>(builder.Services, "shared-name", "durable");
        Account<One>(builder.Services, "other-tenant", "shared");
        Account<One>(builder.Services, "shared-name", "direct");
        Profile<Two>(builder.Services, "shared-name", 1);
        await using var app = builder.Build();
        app.MapGet("/ready", () => "ready");

        // WHY: The client serves exactly the one host this test started and is disposed together with it.
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient();
        client.Timeout = Timeout.InfiniteTimeSpan;

        // Act
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        var answer = await client.GetStringAsync(app.Urls.Single() + "/ready", cancellationToken);

        // Assert
        Assert.Equal("ready", answer);
    }

    [Theory]
    [InlineData("more than one account projection")]
    [InlineData("group mapping names a tenant outside")]
    [InlineData("takeover inventory names a tenant outside")]
    public async Task StartAsync_InvalidLinkedTenant_ThrowsValidationErrorNamingTheContext(
        string failure
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var outside = failure == "more than one account projection"
            ? "tenant"
            : "elsewhere";

        Account<One>(
            builder.Services,
            "tenant",
            "direct",
            new LinkedTenant(
                failure == "more than one account projection"
                    ? "partner"
                    : "other",
                failure == "group mapping names a tenant outside"
                    ? outside
                    : null,
                failure == "takeover inventory names a tenant outside"
                    ? outside
                    : null));

        if (failure == "more than one account projection")
        {
            Account<One>(builder.Services, "partner", "direct");
        }

        await using var app = builder.Build();
        await using var running = app.StopWhenDisposed();

        // Act
        var errorFailure = await Record.ExceptionAsync(() => app.StartAsync(cancellationToken));

        // Assert
        var error = Assert.IsType<OptionsValidationException>(errorFailure);
        Assert.Contains(failure, error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(One), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_TenantLinkedThroughOneProjection_ServesHttp()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        Account<One>(builder.Services, "tenant", "direct", new LinkedTenant("partner", "partner", "partner"));
        await using var app = builder.Build();
        app.MapGet("/ready", () => "ready");

        // WHY: The client serves exactly the one host this test started and is disposed together with it.
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient();
        client.Timeout = Timeout.InfiniteTimeSpan;

        // Act
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        var answer = await client.GetStringAsync(app.Urls.Single() + "/ready", cancellationToken);

        // Assert
        Assert.Equal("ready", answer);
    }

    [Theory]
    [InlineData("direct", nameof(ScimAccountPolicy.DeleteOwnedAccountOnLastSource))]
    [InlineData("direct", nameof(ScimAccountPolicy.TransferWithdrawnRightsOnDetach))]
    [InlineData("shared", nameof(ScimAccountPolicy.DeleteOwnedAccountOnLastSource))]
    [InlineData("shared", nameof(ScimAccountPolicy.TransferWithdrawnRightsOnDetach))]
    public async Task StartAsync_OwnershipSettingWithoutAnOwnershipHost_ThrowsValidationErrorNamingTheSetting(
        string mode,
        string setting
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = OwnershipApplication<PlainHost>(mode, setting);
        await using var running = app.StopWhenDisposed();

        // Act
        var failure = await Record.ExceptionAsync(() => app.StartAsync(cancellationToken));

        // Assert
        var error = Assert.IsType<OptionsValidationException>(failure);
        Assert.StartsWith(setting + " needs", Assert.Single(error.Failures), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("shared")]
    public async Task StartAsync_OwnershipSettingWithAnOwnershipHost_Starts(
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = OwnershipApplication<OwningHost>(
            mode,
            nameof(ScimAccountPolicy.DeleteOwnedAccountOnLastSource));

        // Act
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);

        // Assert
        Assert.True(app.Lifetime.ApplicationStarted.IsCancellationRequested);
    }

    private static WebApplication OwnershipApplication<THost>(
        string mode,
        string setting
    )
        where THost : class, IScimAccountHost<One>
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var policy = new ScimAccountPolicy("tenant", "accounts", 1, null, [])
        {
            DeleteOwnedAccountOnLastSource = setting == nameof(ScimAccountPolicy.DeleteOwnedAccountOnLastSource),
            TransferWithdrawnRightsOnDetach = setting == nameof(ScimAccountPolicy.TransferWithdrawnRightsOnDetach),
        };

        _ = mode == "direct"
            ? builder.Services.AddScimAccountProjection<One, THost>(policy)
            : builder.Services.AddScimSharedAccountProjection<One, One, THost>(
                policy,
                (_, _, _) => throw new InvalidOperationException("Startup opened a connection."));

        return builder.Build();
    }

    private static void Profile<T>(
        IServiceCollection services,
        string tenant,
        long generation
    )
        where T : DbContext
    {
        var fields = new ScimProfileMap<AccountRow>(ScimIdentityResourceTypes.User, "customer-profile", "v1")
            .Text("displayName", target => target.DisplayName)
            .Compile();

        services.AddScimManagedProfile<T, AccountRow>(
            new ScimManagedProfile<AccountRow>(
                tenant,
                "accounts",
                generation,
                fields,
                [new ScimProfileOwner("DisplayName", ["main"])]));
    }

    private static void Account<T>(
        IServiceCollection services,
        string tenant,
        string mode,
        LinkedTenant? linked = null
    )
        where T : DbContext
    {
        services.AddScoped<IScimAccountHost<T>>(_
            => throw new InvalidOperationException("Startup executed host code."));

        var policy = linked is null
            ? new ScimAccountPolicy(tenant, "accounts", 1, null, [])
            : new ScimAccountPolicy(
                tenant,
                "accounts",
                1,
                null,
                linked.RightTenant is null
                    ? []
                    : [new ScimGroupRight("main", "group", "mapping", "reader", Tenant: linked.RightTenant)])
            {
                LinkedTenants = [linked.Tenant],
                Takeover = linked.TakeoverTenant is null
                    ? null
                    : new ScimAccountTakeover(
                        new ScimFilterPath(null, "externalId", null),
                        [new ScimAccountInventory(linked.TakeoverTenant, "main")]),
            };

        switch (mode)
        {
            case "direct": services.AddScimAccountProjection<T, IScimAccountHost<T>>(policy); break;
            case "shared":
                services.AddScimSharedAccountProjection<T, T, IScimAccountHost<T>>(
                    policy,
                    (_, _, _) => throw new InvalidOperationException("Startup opened a connection.")); break;
            case "durable":
                services.AddScoped<IScimTargetReceiver>(_
                    => throw new InvalidOperationException("Startup resolved a receiver."));

                services.AddScimDurableAccountProjection<T, IScimAccountHost<T>, IScimTargetReceiver>(policy, "main");
                break;
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    /// <summary>A linked tenant of the account policy, with the tenants its group mapping and takeover name.</summary>
    private sealed record LinkedTenant(
        string Tenant,
        string? RightTenant,
        string? TakeoverTenant
    );

    private sealed class One : DbContext;

    private sealed class Two : DbContext;

    /// <summary>An account host whose code never runs during a start.</summary>
    [UsedImplicitly(ImplicitUseKindFlags.InstantiatedNoFixedConstructorSignature)]
    private class PlainHost : IScimAccountHost<One>
    {
        public Task<ScimAccountIdentity?> ResolveAsync(
            One db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<ScimLocalAccount> ReadAsync(
            One db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task AuthorizeAsync(
            One db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task ApplyAsync(
            One db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    [UsedImplicitly(ImplicitUseKindFlags.InstantiatedNoFixedConstructorSignature)]
    private sealed class OwningHost : PlainHost, IScimAccountOwnershipHost<One>
    {
        public Task<bool> TryStageOwnedDeletionAsync(
            One db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task TransferRightsAsync(
            One db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    // WHY: The profile registrations only bind the row type and its member; no test creates or fills a row.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AccountRow
    {
        public string? DisplayName { get; set; }
    }
}
