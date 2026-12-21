using System.Text.Json.Nodes;
using Doka.Scim.Accounts;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

public sealed partial class AccountQuickstartTests
{
    [Fact]
    public async Task CreateAsync_InactiveDirectoryUser_LeavesTheAccountUnlocked()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var session = await ReusedSession.StartAsync(_server, cancellationToken);

        // Act
        await session.CreateUserAsync(cancellationToken);

        // Assert
        Assert.False(
            (await session
                .Db
                .Accounts
                .AsNoTracking()
                .SingleAsync(cancellationToken)).SecurityLocked);
    }

    [Fact]
    public async Task ReplaceAsync_AccountLockedInAnotherSession_ReturnsTheDirectoryRepresentation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var session = await ReusedSession.StartAsync(_server, cancellationToken);
        await session.ArrangeLockedElsewhereAsync(cancellationToken);

        // Act
        var replaced = await session.ReplaceAsync("Directory", cancellationToken);

        // Assert
        Assert.True(
            replaced
                .Resource
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(
            "Directory",
            replaced
                .Resource
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task ReplaceAsync_AccountLockedInAnotherSession_KeepsTheLockAndTheLocallyOwnedName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var session = await ReusedSession.StartAsync(_server, cancellationToken);
        await session.ArrangeLockedElsewhereAsync(cancellationToken);

        // Act
        await session.ReplaceAsync("Directory", cancellationToken);

        // Assert
        var saved = await session.ReadAdministeredAccountAsync(cancellationToken);
        Assert.True(saved.SecurityLocked);
        Assert.False(saved.EffectiveActive);
        Assert.True(saved.NameOwnedLocally);
        Assert.Equal("Local", saved.Name);
    }

    [Fact]
    public async Task ReplaceAsync_NameReleasedInAnotherSession_TakesTheNameAndKeepsTheLock()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var session = await ReusedSession.StartAsync(_server, cancellationToken);
        await session.ArrangeLockedElsewhereAsync(cancellationToken);
        await session.ReplaceAsync("Directory", cancellationToken);
        await session.ReleaseNameAsync(cancellationToken);

        // Act
        await session.ReplaceAsync("Released", cancellationToken);

        // Assert
        var released = await session.ReadAdministeredAccountAsync(cancellationToken);
        Assert.Equal("Released", released.Name);
        Assert.False(released.EffectiveActive);
    }

    /// <summary>
    /// A provisioning scope whose context stays in use across writes while an administrator changes the same
    /// account through an independent context of another scope.
    /// </summary>
    private sealed class ReusedSession : IAsyncDisposable
    {
        private readonly AsyncServiceScope _admin;
        private readonly MySqlDatabase _container;
        private readonly AccountContext _independent;
        private readonly AsyncServiceScope _operation;
        private readonly ServiceProvider _provider;

        private readonly ScimProvisioningScope _scope = new(
            AccountQuickstart.Tenant,
            AccountQuickstart.Source,
            AccountQuickstart.Actor);

        private readonly IScimResourceService _service;
        private ApplicationAccount? _administered;
        private string? _id;

        private ReusedSession(
            MySqlDatabase container
        )
        {
            _container = container;
            _provider = new ServiceCollection()
                .AddQuickstartAccounts(container.GetConnectionString(), null)
                .BuildServiceProvider();

            _operation = _provider.CreateAsyncScope();
            Db = _operation.ServiceProvider.GetRequiredService<AccountContext>();
            _service = _operation.ServiceProvider.GetRequiredService<IScimResourceService>();
            _admin = _provider.CreateAsyncScope();
            _independent = _admin.ServiceProvider.GetRequiredService<AccountContext>();
        }

        /// <summary>Gets the context of the provisioning scope.</summary>
        internal AccountContext Db { get; }

        private ApplicationAccount Administered => _administered
            ?? throw new InvalidOperationException("The administrator has not changed the account.");

        public async ValueTask DisposeAsync()
        {
            await _admin.DisposeAsync();
            await _operation.DisposeAsync();
            await _provider.DisposeAsync();
            await _container.DisposeAsync();
        }

        internal static async Task<ReusedSession> StartAsync(
            MySqlServer server,
            CancellationToken cancellationToken
        )
        {
            var container = server.CreateSampleDatabase("account_external_lock");
            await container.StartAsync(cancellationToken);
            var session = new ReusedSession(container);
            await session.Db.Database.MigrateAsync(cancellationToken);

            return session;
        }

        internal async Task CreateUserAsync(
            CancellationToken cancellationToken
        )
        {
            var user = ScimIdentityResourceTypes.User;
            var created = await _service.CreateAsync(
                _scope,
                user,
                Input(
                    user,
                    new JsonObject
                    {
                        ["userName"] = "casey",
                        ["displayName"] = "Initial",
                        ["active"] = false,
                    }),
                cancellationToken);

            _id = IdOf(created);
        }

        /// <summary>
        /// Creates the inactive user, reads its account through the provisioning context and lets the administrator
        /// lock the account and own its name.
        /// </summary>
        internal async Task ArrangeLockedElsewhereAsync(
            CancellationToken cancellationToken
        )
        {
            await CreateUserAsync(cancellationToken);
            await Db
                .Accounts
                .AsTracking()
                .SingleAsync(cancellationToken);

            _administered = await _independent
                .Accounts
                .AsTracking()
                .SingleAsync(cancellationToken);

            _administered.SecurityLocked = true;
            _administered.NameOwnedLocally = true;
            _administered.Name = "Local";
            await _independent.SaveChangesAsync(cancellationToken);
        }

        /// <summary>Lets the administrator hand the name back to the directory.</summary>
        internal async Task ReleaseNameAsync(
            CancellationToken cancellationToken
        )
        {
            Administered.NameOwnedLocally = false;
            await _independent.SaveChangesAsync(cancellationToken);
        }

        /// <summary>Replaces the user with an active state and the given display name.</summary>
        internal Task<ScimResourceSnapshot> ReplaceAsync(
            string displayName,
            CancellationToken cancellationToken
        )
        {
            var user = ScimIdentityResourceTypes.User;
            var id = _id ?? throw new InvalidOperationException("The user was not created.");

            return _service.ReplaceAsync(
                _scope,
                user,
                id,
                Input(
                    user,
                    new JsonObject
                    {
                        ["userName"] = "casey",
                        ["displayName"] = displayName,
                        ["active"] = true,
                    }),
                null,
                cancellationToken);
        }

        internal Task<ApplicationAccount> ReadAdministeredAccountAsync(
            CancellationToken cancellationToken
        ) => _independent
            .Accounts
            .AsNoTracking()
            .SingleAsync(cancellationToken);
    }
}
