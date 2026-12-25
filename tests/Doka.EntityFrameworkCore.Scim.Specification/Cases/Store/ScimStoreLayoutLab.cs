namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Runs every part of the store that builds its own SQL on a host that decides where the SCIM tables are: writes with
/// their inventory lock, a membership, a search, the cursor state and the search budget.
/// </summary>
internal static class ScimStoreLayoutLab
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "layout", "client");

    /// <summary>Creates the tables, runs the store on them and asserts what it returns.</summary>
    internal static async Task RunAsync<TContext>(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    )
        where TContext : DbContext
    {
        var services = new ServiceCollection();
        services.AddDbContext<TContext>(options => database.UseHost(options));
        services.AddScimResourceStore<TContext>("Layout_");
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<TContext>()
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        var userId = await AssertProvisioningAsync(scope.ServiceProvider, cancellationToken);
        await AssertSearchAsync(scope.ServiceProvider, userId, cancellationToken);
        await AssertCursorStateAsync(scope.ServiceProvider, cancellationToken);
        await AssertBudgetAsync(scope.ServiceProvider, cancellationToken);
    }

    /// <summary>Gives the tables of the statements the store writes itself a quoted host name.</summary>
    internal static void RenameTables(
        ModelBuilder modelBuilder
    )
    {
        modelBuilder
            .Entity<ScimResourceRecord>()
            .ToTable("Host \"resource\" rows");

        modelBuilder
            .Entity<ScimJournalInventory>()
            .ToTable("Host inventory rows");

        modelBuilder
            .Entity<ScimMembershipGeneration>()
            .ToTable("Host generation rows");

        modelBuilder
            .Entity<ScimCursorReference>()
            .ToTable("Host \"cursor\" rows");

        modelBuilder
            .Entity<ScimSearchRateState>()
            .ToTable("Host budget rows");
    }

    private static async Task<string> AssertProvisioningAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        var store = services.GetRequiredService<IScimResourceStore>();
        var user = await store.CreateUserAsync(s_scope, new ScimUserCreate("layout-user"), cancellationToken);
        var group = await store.CreateGroupAsync(s_scope, new ScimGroupCreate("Layout"), cancellationToken);
        var type = ScimIdentityResourceTypes.Group;
        await services
            .GetRequiredService<IScimResourceService>()
            .ReplaceAsync(
                s_scope,
                type,
                group.Id,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { type.BaseSchema.Id },
                            displayName = "Layout",
                            members = new[] { new { value = user.Id } },
                        }),
                    type),
                null,
                cancellationToken);

        var member = await services
            .GetRequiredService<IScimResourceService>()
            .GetAsync(s_scope, ScimIdentityResourceTypes.User, user.Id, cancellationToken);

        Assert.Equal(
            group.Id,
            member
                ?.Resource
                .GetProperty("groups")[0]
                .GetProperty("value")
                .GetString());

        return user.Id;
    }

    private static async Task AssertSearchAsync(
        IServiceProvider services,
        string userId,
        CancellationToken cancellationToken
    )
    {
        if (!ScimFilterParser.TryParse("userName eq \"layout-user\"", out var filter, out _))
        {
            throw new InvalidOperationException("The arranged filter does not parse.");
        }

        var page = await services
            .GetRequiredService<IScimIdentitySearch>()
            .SearchAsync(
                new ScimIdentitySearchRequest(
                    s_scope,
                    ScimIdentityResourceTypes.User,
                    filter,
                    "userName",
                    false,
                    1,
                    10,
                    true,
                    null,
                    (_, _) => true,
                    null),
                cancellationToken);

        Assert.Equal(
            userId,
            Assert.Single(page.Resources)
                .Id);
    }

    private static async Task AssertCursorStateAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        var store = services.GetRequiredService<IScimCursorStateStore>();
        byte[] state = [1, 2, 3];
        await store.SaveAsync(s_scope, "layout", state, DateTimeOffset.UtcNow.AddMinutes(5), cancellationToken);

        Assert.Equal(state, await store.ReadAsync(s_scope, "layout", cancellationToken));
    }

    private static async Task AssertBudgetAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        var ledger = services.GetRequiredService<IScimSearchRateStorage>();
        var budget = ScimAdapterValues.SharedBudget;
        await ledger.ExchangeAsync(
            [budget],
            records =>
            {
                records[budget] = "charged";

                return true;
            },
            cancellationToken);

        Assert.True(await ledger.ExchangeAsync([budget], records => records[budget] == "charged", cancellationToken));
    }
}
