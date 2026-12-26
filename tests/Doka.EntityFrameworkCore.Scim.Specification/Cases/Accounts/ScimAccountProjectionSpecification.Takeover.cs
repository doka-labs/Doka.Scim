using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// One account, one user per tenant: a second live link of a tenant is refused, and a new user whose key matches a
/// linked user takes the account over in one operation, in another tenant or in the same one.
/// </summary>
public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    private const string PersonKey = "person-7";

    [Theory]
    [DatabaseLines("hr")]
    [DatabaseLines("csv")]
    public async Task LinkAsync_SecondUserOfTheSameTenant_Returns409AndKeepsTheFirstLink(
        int databaseLevel,
        int efLevel,
        string secondSource
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        var first = await takeover.CreateAsync(Hr, "first", "key-1");
        await takeover.Admin.LinkAsync(Hr, "app", first, Account, 0, TestCancellationToken);
        var secondScope = new ScimProvisioningScope("tenant", secondSource, "admin");
        var second = await takeover.CreateAsync(secondScope, "second", "key-2");

        // Act
        var error = await Record.ExceptionAsync(() => takeover.Admin.LinkAsync(
            secondScope,
            "app",
            second,
            Account,
            0,
            TestCancellationToken));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((409, ScimErrorKeywords.Uniqueness), (conflict.Status, conflict.ScimType));

        await using var fresh = Create(database, connection);
        var restarted = Takeover.Create(fresh, Hr);
        Assert.Null((await restarted.Admin.InspectAsync(secondScope, "app", second, TestCancellationToken))?.Account);
        Assert.Equal((Account, false), await restarted.LinkAsync(Hr, first));
    }

    [Theory]
    [DatabaseLines]
    public async Task LinkAsync_UserOfAnotherTenant_LinksTheSameAccountNextToTheFirstLink(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        var first = await takeover.CreateAsync(Hr, "first", "key-1");
        await takeover.Admin.LinkAsync(Hr, "app", first, Account, 0, TestCancellationToken);
        var partner = await takeover.CreateAsync(Csv, "partner", "key-2");

        // Act
        await takeover.Admin.LinkAsync(Csv, "app", partner, Account, 0, TestCancellationToken);

        // Assert
        Assert.Equal(
            ((Account, false), (Account, false)),
            (await takeover.LinkAsync(Hr, first), await takeover.LinkAsync(Csv, partner)));
    }

    [Theory]
    [DatabaseLines("partner")]
    [DatabaseLines("tenant")]
    public async Task CreateUserAsync_KeyOfALinkedUser_TakesTheAccountOverAndEndsTheOldLink(
        int databaseLevel,
        int efLevel,
        string oldTenant
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        var oldScope = new ScimProvisioningScope(oldTenant, "hr", "admin");
        var old = await takeover.CreateLinkedAsync(oldScope, "old-login");

        // Act
        var current = await takeover.CreateAsync(Hr, "new-login", PersonKey);

        // Assert
        Assert.Equal(
            ((Account, false), (Account, true)),
            (await takeover.LinkAsync(Hr, current), await takeover.LinkAsync(oldScope, old)));
    }

    [Theory]
    [DatabaseLines("partner")]
    [DatabaseLines("tenant")]
    public async Task CreateUserAsync_KeyOfALinkedUser_ProjectsTheAccountOnceAndKeepsItActive(
        int databaseLevel,
        int efLevel,
        string oldTenant
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        await takeover.CreateLinkedAsync(new ScimProvisioningScope(oldTenant, "hr", "admin"), "old-login");
        var before = takeover.Host.Applied.Count;

        // Act
        await takeover.CreateAsync(Hr, "new-login", PersonKey);

        // Assert
        var projection = Assert.Single(takeover.Host.Applied.Skip(before));
        Assert.Equal(
            (true, true, 1),
            (projection.DesiredActive, projection.EffectiveActive, projection.RemainingLinks));

        Assert.True((await db.Accounts.SingleAsync(TestCancellationToken)).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_KeyOfTwoUsers_Returns409AndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        await takeover.CreateLinkedAsync(PartnerHr, "partner-login");
        await takeover.CreateAsync(Hr, "unlinked-login", PersonKey);

        // Act
        var error = await Record.ExceptionAsync(() => takeover.CreateAsync(Hr, "new-login", PersonKey));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((409, ScimErrorKeywords.Uniqueness), (conflict.Status, conflict.ScimType));

        Assert.Equal(
            2,
            await db
                .Set<ScimUser>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_KeyWithoutALinkedUser_LeavesTheUserUnlinked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        var takeover = Takeover.Create(db, Hr);
        await takeover.CreateAsync(PartnerHr, "partner-login", PersonKey);

        // Act
        var current = await takeover.CreateAsync(Hr, "new-login", PersonKey);

        // Assert
        Assert.Null((await takeover.Admin.InspectAsync(Hr, "app", current, TestCancellationToken))?.Account);
    }

    /// <summary>
    /// A store whose account policy links the home tenant and the partner tenant and hands an account over by
    /// externalId within and across both HR inventories.
    /// </summary>
    private sealed class Takeover
    {
        private Takeover(
            EfScimStore<Db> store,
            ScimAccountAdministration<Db> admin,
            Host host
        )
        {
            Store = store;
            Admin = admin;
            Host = host;
        }

        private EfScimStore<Db> Store { get; }
        internal ScimAccountAdministration<Db> Admin { get; }
        internal Host Host { get; }

        internal static Takeover Create(
            Db db,
            ScimProvisioningScope home,
            IEnumerable<ScimGroupRight>? rights = null,
            ScimManagedProfile<LocalAccount>? profile = null
        )
        {
            var policy = new ScimAccountPolicy(home.TenantId, "app", 1, "hr", rights ?? [])
            {
                LinkedTenants = ["partner"],
                Takeover = new ScimAccountTakeover(
                    new ScimFilterPath(null, "externalId", null),
                    [new ScimAccountInventory("partner", "hr"), new ScimAccountInventory(home.TenantId, "hr")]),
            };

            var host = new Host { Profile = profile?.Projection };
            var mapping = new ScimAccountMapping<Db>(policy, host, TimeProvider.System)
            {
                Search = new EfScimIdentitySearch<Db>(db, new ScimUserNamePreparation()),
                Profile = profile is null
                    ? null
                    : new ScimManagedProfileMapping<Db, LocalAccount>(profile),
            };

            var store = CreateStore(db, mapping);

            return new Takeover(store, new ScimAccountAdministration<Db>(store, [mapping]), host);
        }

        internal async Task<string> CreateAsync(
            ScimProvisioningScope scope,
            string userName,
            string? key,
            string? displayName = null
        ) => (await Store.CreateUserAsync(
            scope,
            new ScimUserCreate(userName, key, displayName, true),
            TestCancellationToken)).Id;

        internal Task<ScimResourceSnapshot> ReplaceAsync(
            ScimProvisioningScope scope,
            string id,
            JsonObject document
        ) => Replace(Store, scope, ScimIdentityResourceTypes.User, id, document);

        internal Task DeleteAsync(
            ScimProvisioningScope scope,
            string id
        ) => Store.DeleteAsync(scope, ScimIdentityResourceTypes.User, id, null, TestCancellationToken);

        internal async Task<string> CreateGroupAsync(
            ScimProvisioningScope scope,
            string displayName,
            IEnumerable<string> members
        )
        {
            var group = await Store.CreateGroupAsync(scope, new ScimGroupCreate(displayName), TestCancellationToken);
            await ReplaceGroupAsync(scope, group.Id, displayName, members);

            return group.Id;
        }

        internal Task<ScimResourceSnapshot> ReplaceGroupAsync(
            ScimProvisioningScope scope,
            string id,
            string displayName,
            IEnumerable<string> members
        ) => Replace(
            Store,
            scope,
            ScimIdentityResourceTypes.Group,
            id,
            new JsonObject
            {
                ["displayName"] = displayName,
                ["members"] = new JsonArray(
                    members
                        .Select(member => (JsonNode)new JsonObject { ["value"] = member })
                        .ToArray()),
            });

        /// <summary>Creates a user with the person key that the host resolves to the account automatically.</summary>
        internal async Task<string> CreateLinkedAsync(
            ScimProvisioningScope scope,
            string userName
        )
        {
            Host.Automatic = true;
            var id = await CreateAsync(scope, userName, PersonKey);
            Host.Automatic = false;

            return id;
        }

        internal async Task<(ScimAccountIdentity? Account, bool Detached)> LinkAsync(
            ScimProvisioningScope scope,
            string user
        )
        {
            var link = await Admin.InspectAsync(scope, "app", user, TestCancellationToken)
                ?? throw new InvalidOperationException("The arranged link is missing.");

            return (link.Account, link.Detached);
        }
    }
}
