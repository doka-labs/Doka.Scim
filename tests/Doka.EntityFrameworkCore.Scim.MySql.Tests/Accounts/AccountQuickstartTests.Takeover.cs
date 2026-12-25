using System.Text.Json.Nodes;
using Doka.Scim.Accounts;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

/// <summary>
/// A person moves from the partner tenant to the home tenant: the new user takes over the application account by its
/// externalId, without host code and without a new account.
/// </summary>
public sealed partial class AccountQuickstartTests
{
    [Fact]
    public async Task CreateAsync_HomeUserWithThePartnerUsersExternalId_KeepsTheOneActiveAccountWithTheNewName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var takeover = await QuickstartTakeover.StartAsync(_server, cancellationToken);
        var original = await takeover.CreateUserAsync(
            AccountQuickstart.PartnerTenant,
            "partner-login",
            cancellationToken);

        // Act
        await takeover.CreateUserAsync(AccountQuickstart.Tenant, "home-login", cancellationToken);

        // Assert
        var account = Assert.Single(await takeover.ReadAccountsAsync(cancellationToken));
        Assert.Equal((original, true, "Home Name"), (account.ScimId, account.EffectiveActive, account.Name));
    }

    [Fact]
    public async Task CreateAsync_HomeUserWithThePartnerUsersExternalId_EndsThePartnerLink()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var takeover = await QuickstartTakeover.StartAsync(_server, cancellationToken);
        await takeover.CreateUserAsync(AccountQuickstart.PartnerTenant, "partner-login", cancellationToken);

        // Act
        await takeover.CreateUserAsync(AccountQuickstart.Tenant, "home-login", cancellationToken);

        // Assert
        Assert.Equal(
            [(AccountQuickstart.Tenant, false), (AccountQuickstart.PartnerTenant, true)],
            await takeover.ReadLinksAsync(cancellationToken));
    }

    /// <summary>The quickstart registration on a migrated database, written by both tenants.</summary>
    private sealed class QuickstartTakeover : IAsyncDisposable
    {
        private readonly MySqlDatabase _container;

        private QuickstartTakeover(
            MySqlDatabase container
        )
        {
            _container = container;
            App = new ServiceCollection()
                .AddQuickstartAccounts(container.GetConnectionString(), null)
                .BuildServiceProvider();
        }

        private ServiceProvider App { get; }

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            await _container.DisposeAsync();
        }

        internal static async Task<QuickstartTakeover> StartAsync(
            MySqlServer server,
            CancellationToken cancellationToken
        )
        {
            var container = server.CreateSampleDatabase("account_takeover");
            await container.StartAsync(cancellationToken);
            var takeover = new QuickstartTakeover(container);
            await using var operation = takeover.App.CreateAsyncScope();
            await operation
                .ServiceProvider
                .GetRequiredService<AccountContext>()
                .Database
                .MigrateAsync(cancellationToken);

            return takeover;
        }

        internal async Task<string> CreateUserAsync(
            string tenant,
            string userName,
            CancellationToken cancellationToken
        )
        {
            await using var operation = App.CreateAsyncScope();
            var type = ScimIdentityResourceTypes.User;
            var user = await operation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    new ScimProvisioningScope(tenant, AccountQuickstart.Source, AccountQuickstart.Actor),
                    type,
                    Input(
                        type,
                        new JsonObject
                        {
                            ["userName"] = userName,
                            ["displayName"] = tenant == AccountQuickstart.Tenant
                                ? "Home Name"
                                : "Partner Name",
                            ["externalId"] = "employee-7",
                            ["active"] = true,
                        }),
                    cancellationToken);

            return IdOf(user);
        }

        internal async Task<List<ApplicationAccount>> ReadAccountsAsync(
            CancellationToken cancellationToken
        )
        {
            await using var operation = App.CreateAsyncScope();

            return await operation
                .ServiceProvider
                .GetRequiredService<AccountContext>()
                .Accounts
                .AsNoTracking()
                .ToListAsync(cancellationToken);
        }

        /// <summary>Reads the tenant of each account link and whether it ended, in tenant order.</summary>
        internal async Task<List<(string Tenant, bool Detached)>> ReadLinksAsync(
            CancellationToken cancellationToken
        )
        {
            await using var operation = App.CreateAsyncScope();
            var links = await operation
                .ServiceProvider
                .GetRequiredService<AccountContext>()
                .Set<ScimAccountLink>()
                .AsNoTracking()
                .Where(link => link.AccountId != null)
                .Select(link => new
                {
                    link.Tenant,
                    link.Detached,
                })
                .ToListAsync(cancellationToken);

            return links
                .Select(link => (link.Tenant, link.Detached))
                .OrderBy(link => link.Tenant, StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToList();
        }
    }
}
