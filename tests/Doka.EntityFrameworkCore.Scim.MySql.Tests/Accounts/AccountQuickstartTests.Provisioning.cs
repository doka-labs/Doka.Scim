using System.Text.Json.Nodes;
using Doka.Scim.Accounts;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

public sealed partial class AccountQuickstartTests
{
    [Fact]
    public async Task MigrateAsync_QuickstartDatabase_AppliesTheMigrations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateSampleDatabase("account_quickstart");
        await container.StartAsync(cancellationToken);
        await using var setup = new ServiceCollection()
            .AddQuickstartAccounts(container.GetConnectionString(), null)
            .BuildServiceProvider();

        await using var operation = setup.CreateAsyncScope();
        var db = operation.ServiceProvider.GetRequiredService<AccountContext>();

        // Act
        await db.Database.MigrateAsync(cancellationToken);

        // Assert
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync(cancellationToken));
    }

    [Fact]
    public async Task CreateAsync_DirectoryUser_ProjectsNameLocaleAndActivityIntoTheAccount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);

        // Act
        await quickstart.CreateUserAsync(cancellationToken);

        // Assert
        var local = await quickstart.ReadAccountAsync(cancellationToken);
        Assert.Equal("Casey", local.Name);
        Assert.Equal("DE", local.Locale);
        Assert.True(local.EffectiveActive);
    }

    [Fact]
    public async Task ReplaceAsync_ReadersGainTheUser_SetsTheScimReader()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);
        await quickstart.ArrangeLocallyOwnedAccountAsync(cancellationToken);

        // Act
        await quickstart.ReplaceReadersAsync(true, cancellationToken);

        // Assert
        Assert.True((await quickstart.ReadAccountAsync(cancellationToken)).ScimReader);
    }

    [Fact]
    public async Task ReplaceAsync_ReadersLoseTheUser_ClearsOnlyTheScimReader()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);
        await quickstart.ArrangeLocallyOwnedAccountAsync(cancellationToken);
        await quickstart.ReplaceReadersAsync(true, cancellationToken);

        // Act
        await quickstart.ReplaceReadersAsync(false, cancellationToken);

        // Assert
        var removed = await quickstart.ReadAccountAsync(cancellationToken);
        Assert.False(removed.ScimReader);
        Assert.True(removed.LocalReader);
    }

    [Fact]
    public async Task ReplaceAsync_ReaderDeactivatedByTheDirectory_DeactivatesAndKeepsTheLocalState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);
        await quickstart.ArrangeReaderAsync(cancellationToken);

        // Act
        await quickstart.DeactivateAsync(cancellationToken);

        // Assert
        var account = await quickstart.ReadAccountAsync(cancellationToken);
        Assert.False(account.EffectiveActive);
        Assert.False(account.ScimReader);
        Assert.True(account.LocalReader);
        Assert.Equal("Local name", account.Name);
    }

    [Fact]
    public async Task ReplaceAsync_UnapprovedAttribute_IsForbidden()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);
        await quickstart.ArrangeReaderAsync(cancellationToken);
        await quickstart.DeactivateAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => quickstart.ReplaceWithTitleAsync(cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task CreateUserAsync_UnauthorizedActor_Throws()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);
        await quickstart.ArrangeDeactivatedAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => quickstart.CreateAsUnauthorizedActorAsync(cancellationToken));

        // Assert
        Assert.IsType<UnauthorizedAccessException>(error);
    }

    [Fact]
    public async Task CreateUserAsync_AccountMappingRejectsTheStagedAccount_ThrowsTheValidationError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);
        await quickstart.ArrangeRefusedWritesAsync(cancellationToken);
        var rejecting = new RejectStagedAccount();

        // Act
        var error = await Record.ExceptionAsync(() => quickstart.CreateRejectedAsync(rejecting, cancellationToken));

        // Assert
        Assert.Equal(
            "Account validation rejected this change.",
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.True(rejecting.SawAddedAccount);
    }

    [Fact]
    public async Task CreateUserAsync_RejectedAfterRefusedWrites_LeavesOnlyTheAuthorizedState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var quickstart = await QuickstartProvisioning.StartAsync(_server, cancellationToken);
        await quickstart.ArrangeRefusedWritesAsync(cancellationToken);

        // Act
        _ = await Record.ExceptionAsync(()
            => quickstart.CreateRejectedAsync(new RejectStagedAccount(), cancellationToken));

        // Assert
        await using var verify = quickstart.App.CreateAsyncScope();
        var persisted = verify.ServiceProvider.GetRequiredService<AccountContext>();
        Assert.Single(
            await persisted
                .ScimUsers
                .AsNoTracking()
                .ToListAsync(cancellationToken));

        Assert.Equal(
            2,
            await persisted
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));

        var entries = await persisted
            .Set<ScimJournalEntry>()
            .ToListAsync(cancellationToken);

        Assert.All(entries, entry => Assert.Equal(AccountQuickstart.Actor, entry.ActorId));
        Assert.Equal(6, entries.Count(entry => entry.Operation != "membership"));
    }

    /// <summary>
    /// A quickstart database whose readers group grants account rights and a scope that may write only the approved
    /// user and group fields.
    /// </summary>
    private sealed class QuickstartProvisioning : IAsyncDisposable
    {
        private readonly string _connection;
        private readonly MySqlDatabase _container;
        private readonly string _groupId;

        private readonly ScimProvisioningScope _scope = new(
            AccountQuickstart.Tenant,
            AccountQuickstart.Source,
            AccountQuickstart.Actor,
            (schema, path) => schema == ScimIdentityResourceTypes.User.BaseSchema.Id
                ? path is "userName" or "displayName" or "active" or "preferredLanguage"
                : schema == ScimIdentityResourceTypes.Group.BaseSchema.Id
                && path is "displayName" or "members" or "members.value");

        private string? _id;

        private QuickstartProvisioning(
            MySqlDatabase container,
            string groupId
        )
        {
            _container = container;
            _connection = container.GetConnectionString();
            _groupId = groupId;
            App = new ServiceCollection()
                .AddQuickstartAccounts(_connection, groupId)
                .BuildServiceProvider();
        }

        internal ServiceProvider App { get; }

        private string Id => _id ?? throw new InvalidOperationException("The user was not created.");

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            await _container.DisposeAsync();
        }

        internal static async Task<QuickstartProvisioning> StartAsync(
            MySqlServer server,
            CancellationToken cancellationToken
        )
        {
            var container = server.CreateSampleDatabase("account_quickstart");
            await container.StartAsync(cancellationToken);
            await using var setup = new ServiceCollection()
                .AddQuickstartAccounts(container.GetConnectionString(), null)
                .BuildServiceProvider();

            await using var operation = setup.CreateAsyncScope();
            await operation
                .ServiceProvider
                .GetRequiredService<AccountContext>()
                .Database
                .MigrateAsync(cancellationToken);

            var scope = new ScimProvisioningScope(
                AccountQuickstart.Tenant,
                AccountQuickstart.Source,
                AccountQuickstart.Actor);

            var group = await operation
                .ServiceProvider
                .GetRequiredService<IScimResourceStore>()
                .CreateGroupAsync(scope, new ScimGroupCreate("Readers"), cancellationToken);

            return new QuickstartProvisioning(container, group.Id);
        }

        internal async Task CreateUserAsync(
            CancellationToken cancellationToken
        )
        {
            await using var operation = App.CreateAsyncScope();
            var type = ScimIdentityResourceTypes.User;
            var user = await operation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    _scope,
                    type,
                    Input(
                        type,
                        new JsonObject
                        {
                            ["userName"] = "casey",
                            ["displayName"] = "Casey",
                            ["preferredLanguage"] = "de",
                            ["active"] = true,
                        }),
                    cancellationToken);

            _id = IdOf(user);
        }

        /// <summary>
        /// Creates the user and lets the application own its name and grant it the local reader flag.
        /// </summary>
        internal async Task ArrangeLocallyOwnedAccountAsync(
            CancellationToken cancellationToken
        )
        {
            await CreateUserAsync(cancellationToken);
            await using var operation = App.CreateAsyncScope();
            var db = operation.ServiceProvider.GetRequiredService<AccountContext>();
            var local = await db
                .Accounts
                .AsTracking()
                .SingleAsync(cancellationToken);

            local.LocalReader = true;
            local.NameOwnedLocally = true;
            local.Name = "Local name";
            await db.SaveChangesAsync(cancellationToken);
        }

        /// <summary>Adds the user to the readers group, removes it and adds it again.</summary>
        internal async Task ArrangeReaderAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeLocallyOwnedAccountAsync(cancellationToken);
            await ReplaceReadersAsync(true, cancellationToken);
            await ReplaceReadersAsync(false, cancellationToken);
            await ReplaceReadersAsync(true, cancellationToken);
        }

        internal async Task ArrangeDeactivatedAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeReaderAsync(cancellationToken);
            await DeactivateAsync(cancellationToken);
            _ = await Record.ExceptionAsync(() => ReplaceWithTitleAsync(cancellationToken));
        }

        internal async Task ArrangeRefusedWritesAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeDeactivatedAsync(cancellationToken);
            _ = await Record.ExceptionAsync(() => CreateAsUnauthorizedActorAsync(cancellationToken));
        }

        /// <summary>Replaces the readers group with or without the user as its member.</summary>
        internal async Task ReplaceReadersAsync(
            bool withUser,
            CancellationToken cancellationToken
        )
        {
            var group = ScimIdentityResourceTypes.Group;
            var fields = new JsonObject { ["displayName"] = "Readers" };
            if (withUser)
            {
                fields["members"] = new JsonArray(new JsonObject { ["value"] = Id });
            }

            await using var operation = App.CreateAsyncScope();
            await operation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .ReplaceAsync(_scope, group, _groupId, Input(group, fields), null, cancellationToken);
        }

        internal Task<ScimResourceSnapshot> DeactivateAsync(
            CancellationToken cancellationToken
        ) => ReplaceUserAsync(
            new JsonObject
            {
                ["userName"] = "casey",
                ["displayName"] = "Directory name",
                ["active"] = false,
            },
            cancellationToken);

        internal Task<ScimResourceSnapshot> ReplaceWithTitleAsync(
            CancellationToken cancellationToken
        ) => ReplaceUserAsync(
            new JsonObject
            {
                ["userName"] = "casey",
                ["title"] = "unapproved",
            },
            cancellationToken);

        internal async Task CreateAsUnauthorizedActorAsync(
            CancellationToken cancellationToken
        )
        {
            var otherActor = new ScimProvisioningScope(
                AccountQuickstart.Tenant,
                AccountQuickstart.Source,
                "unauthorized");

            await using var denied = App.CreateAsyncScope();
            await denied
                .ServiceProvider
                .GetRequiredService<IScimResourceStore>()
                .CreateUserAsync(otherActor, new ScimUserCreate("unapproved"), cancellationToken);
        }

        /// <summary>Creates a user in a host whose account mapping rejects every staged account.</summary>
        internal async Task CreateRejectedAsync(
            RejectStagedAccount rejecting,
            CancellationToken cancellationToken
        )
        {
            var services = new ServiceCollection().AddQuickstartAccounts(_connection, _groupId);
            services.AddScoped<IScimResourceMapping<AccountContext>>(_ => rejecting);
            await using var testHost = services.BuildServiceProvider();
            await using var operation = testHost.CreateAsyncScope();
            await operation
                .ServiceProvider
                .GetRequiredService<IScimResourceStore>()
                .CreateUserAsync(_scope, new ScimUserCreate("rollback"), cancellationToken);
        }

        internal async Task<ApplicationAccount> ReadAccountAsync(
            CancellationToken cancellationToken
        )
        {
            await using var operation = App.CreateAsyncScope();

            return await operation
                .ServiceProvider
                .GetRequiredService<AccountContext>()
                .Accounts
                .AsNoTracking()
                .SingleAsync(cancellationToken);
        }

        private async Task<ScimResourceSnapshot> ReplaceUserAsync(
            JsonObject fields,
            CancellationToken cancellationToken
        )
        {
            var type = ScimIdentityResourceTypes.User;
            await using var operation = App.CreateAsyncScope();

            return await operation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .ReplaceAsync(_scope, type, Id, Input(type, fields), null, cancellationToken);
        }
    }

    /// <summary>Rejects every staged account and records whether the rejected account was still pending.</summary>
    private sealed class RejectStagedAccount : IScimResourceMapping<AccountContext>
    {
        internal bool SawAddedAccount { get; private set; }

        public Task StageAsync(
            AccountContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            SawAddedAccount = context.Accounts.Local.Any(account => context.Entry(account)
                    .State
                == EntityState.Added);

            throw new InvalidOperationException("Account validation rejected this change.");
        }
    }
}
