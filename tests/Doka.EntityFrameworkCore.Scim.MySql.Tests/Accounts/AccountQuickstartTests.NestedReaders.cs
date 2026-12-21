using System.Text.Json.Nodes;
using Doka.Scim.Accounts;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

public sealed partial class AccountQuickstartTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_ReadersGainTheUserDirectly_GrantsADirectReaderRight(
        bool includeIndirectReaders
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var readers = await NestedReaders.StartAsync(_server, includeIndirectReaders, cancellationToken);

        // Act
        await readers.ReplaceReadersAsync(cancellationToken, readers.TeamId, readers.UserId);

        // Assert
        await AssertReaderStateAsync(readers, [new ReaderRight(readers.ReadersId, true)], cancellationToken);
    }

    [Fact]
    public async Task ReplaceAsync_DirectMembershipRemovedWithoutIndirectReaders_RevokesTheReaderRight()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var readers = await NestedReaders.StartAsync(_server, false, cancellationToken);
        await readers.ArrangeDirectReaderAsync(cancellationToken);

        // Act
        await readers.ReplaceReadersAsync(cancellationToken, readers.TeamId);

        // Assert
        await AssertReaderStateAsync(readers, [], cancellationToken);
    }

    [Fact]
    public async Task ReplaceAsync_DirectMembershipRemovedWithIndirectReaders_KeepsAnIndirectReaderRight()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var readers = await NestedReaders.StartAsync(_server, true, cancellationToken);
        await readers.ArrangeDirectReaderAsync(cancellationToken);

        // Act
        await readers.ReplaceReadersAsync(cancellationToken, readers.TeamId);

        // Assert
        await AssertReaderStateAsync(readers, [new ReaderRight(readers.ReadersId, false)], cancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceAsync_DirectMembershipRestored_GrantsTheOriginalRightDirectlyAgain(
        bool includeIndirectReaders
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var readers = await NestedReaders.StartAsync(_server, includeIndirectReaders, cancellationToken);
        await readers.ArrangeDirectReaderAsync(cancellationToken);
        await readers.ReplaceReadersAsync(cancellationToken, readers.TeamId);

        // Act
        await readers.ReplaceReadersAsync(cancellationToken, readers.TeamId, readers.UserId);

        // Assert
        await AssertReaderStateAsync(readers, [new ReaderRight(readers.ReadersId, true)], cancellationToken);
        Assert.Equal(readers.OriginalRight, await readers.ReadRightIdAsync(cancellationToken));
    }

    [Fact]
    public async Task DeleteAsync_DirectTeamDeletedWithoutIndirectReaders_RevokesTheReaderRight()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var readers = await NestedReaders.StartAsync(_server, false, cancellationToken);
        await readers.ArrangeTwoNestedTeamsAsync(cancellationToken);

        // Act
        await readers.DeleteTeamAsync(readers.TeamId, cancellationToken);

        // Assert
        await AssertReaderStateAsync(readers, [], cancellationToken);
    }

    [Fact]
    public async Task DeleteAsync_OneOfTwoNestedTeamsDeletedWithIndirectReaders_KeepsTheOriginalRightIndirectly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var readers = await NestedReaders.StartAsync(_server, true, cancellationToken);
        await readers.ArrangeTwoNestedTeamsAsync(cancellationToken);

        // Act
        await readers.DeleteTeamAsync(readers.TeamId, cancellationToken);

        // Assert
        await AssertReaderStateAsync(readers, [new ReaderRight(readers.ReadersId, false)], cancellationToken);
        Assert.Equal(readers.OriginalRight, await readers.ReadRightIdAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteAsync_LastNestedTeamDeleted_RevokesTheReaderRight(
        bool includeIndirectReaders
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var readers = await NestedReaders.StartAsync(_server, includeIndirectReaders, cancellationToken);
        await readers.ArrangeTwoNestedTeamsAsync(cancellationToken);
        await readers.DeleteTeamAsync(readers.TeamId, cancellationToken);

        // Act
        await readers.DeleteTeamAsync(readers.SecondTeamId, cancellationToken);

        // Assert
        await AssertReaderStateAsync(readers, [], cancellationToken);
    }

    /// <summary>
    /// Asserts the reader rights of the account, that its SCIM reader flag follows them and that the locally granted
    /// reader flag stays set.
    /// </summary>
    private static async Task AssertReaderStateAsync(
        NestedReaders readers,
        ReaderRight[] expected,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(expected, await readers.ReadRightsAsync(cancellationToken));
        var account = await readers
            .Db
            .Accounts
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        Assert.Equal(expected.Length > 0, account.ScimReader);
        Assert.True(account.LocalReader);
    }

    /// <summary>
    /// The readers group a reader right of the account comes from, and whether it is a direct member.
    /// </summary>

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ReaderRight(
        string GroupId,
        bool Direct
    );

    /// <summary>
    /// A quickstart database whose readers group grants account rights, a local reader account and two teams that
    /// hold the user; the readers group nests the teams and the user.
    /// </summary>
    private sealed class NestedReaders : IAsyncDisposable
    {
        private readonly ServiceProvider _app;
        private readonly MySqlDatabase _container;

        private readonly ScimProvisioningScope _scope = new(
            AccountQuickstart.Tenant,
            AccountQuickstart.Source,
            AccountQuickstart.Actor);

        private readonly IScimResourceService _service;
        private readonly AsyncServiceScope _write;
        private string? _originalRight;

        private NestedReaders(
            MySqlDatabase container,
            string readersId,
            bool includeIndirectReaders
        )
        {
            _container = container;
            ReadersId = readersId;
            var services = new ServiceCollection();
            services.AddQuickstartAccounts(container.GetConnectionString(), readersId, includeIndirectReaders);
            _app = services.BuildServiceProvider();
            _write = _app.CreateAsyncScope();
            _service = _write.ServiceProvider.GetRequiredService<IScimResourceService>();
            Db = _write.ServiceProvider.GetRequiredService<AccountContext>();
        }

        internal AccountContext Db { get; }

        internal string ReadersId { get; }

        internal string UserId { get; private set; } = string.Empty;

        internal string TeamId { get; private set; } = string.Empty;

        internal string SecondTeamId { get; private set; } = string.Empty;

        /// <summary>Gets the id of the reader right the first direct membership granted.</summary>
        internal string OriginalRight => _originalRight
            ?? throw new InvalidOperationException("No direct reader right was granted.");

        public async ValueTask DisposeAsync()
        {
            await _write.DisposeAsync();
            await _app.DisposeAsync();
            await _container.DisposeAsync();
        }

        internal static async Task<NestedReaders> StartAsync(
            MySqlServer server,
            bool includeIndirectReaders,
            CancellationToken cancellationToken
        )
        {
            var container = server.CreateSampleDatabase("nested_readers");
            await container.StartAsync(cancellationToken);
            var readersId = await CreateReadersAsync(container.GetConnectionString(), cancellationToken);
            var readers = new NestedReaders(container, readersId, includeIndirectReaders);
            await readers.CreateLocalReaderWithTeamsAsync(cancellationToken);

            return readers;
        }

        /// <summary>Replaces the members of the readers group.</summary>
        internal Task<ScimResourceSnapshot> ReplaceReadersAsync(
            CancellationToken cancellationToken,
            params string[] memberIds
        ) => _service.ReplaceAsync(
            _scope,
            ScimIdentityResourceTypes.Group,
            ReadersId,
            Input(
                ScimIdentityResourceTypes.Group,
                new JsonObject
                {
                    ["displayName"] = "Readers",
                    ["members"] = new JsonArray(
                        memberIds
                            .Select(id => (JsonNode)new JsonObject { ["value"] = id })
                            .ToArray()),
                }),
            null,
            cancellationToken);

        internal Task DeleteTeamAsync(
            string teamId,
            CancellationToken cancellationToken
        ) => _service.DeleteAsync(_scope, ScimIdentityResourceTypes.Group, teamId, null, cancellationToken);

        /// <summary>Lets the readers group hold the first team and the user and keeps the granted right.</summary>
        internal async Task ArrangeDirectReaderAsync(
            CancellationToken cancellationToken
        )
        {
            await ReplaceReadersAsync(cancellationToken, TeamId, UserId);
            _originalRight = await ReadRightIdAsync(cancellationToken);
        }

        /// <summary>
        /// Grants the direct right, removes and restores the direct membership and nests both teams without the user.
        /// </summary>
        internal async Task ArrangeTwoNestedTeamsAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeDirectReaderAsync(cancellationToken);
            await ReplaceReadersAsync(cancellationToken, TeamId);
            await ReplaceReadersAsync(cancellationToken, TeamId, UserId);
            await ReplaceReadersAsync(cancellationToken, TeamId, SecondTeamId);
        }

        internal Task<ReaderRight[]> ReadRightsAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimAccountRight>()
            .AsNoTracking()
            .Select(row => new ReaderRight(row.GroupId, row.Direct))
            .ToArrayAsync(cancellationToken);

        internal Task<string> ReadRightIdAsync(
            CancellationToken cancellationToken
        ) => Db
            .Set<ScimAccountRight>()
            .Select(row => row.Id)
            .SingleAsync(cancellationToken);

        private static async Task<string> CreateReadersAsync(
            string connection,
            CancellationToken cancellationToken
        )
        {
            await using var setup = new ServiceCollection()
                .AddQuickstartAccounts(connection, null)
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

            return (await operation
                .ServiceProvider
                .GetRequiredService<IScimResourceStore>()
                .CreateGroupAsync(scope, new ScimGroupCreate("Readers"), cancellationToken)).Id;
        }

        /// <summary>Creates the user, grants its account the local reader flag and creates both teams.</summary>
        private async Task CreateLocalReaderWithTeamsAsync(
            CancellationToken cancellationToken
        )
        {
            var store = _write.ServiceProvider.GetRequiredService<IScimResourceStore>();
            UserId = (await store.CreateUserAsync(_scope, new ScimUserCreate("casey", Active: true), cancellationToken))
                .Id;

            var local = await Db
                .Accounts
                .AsTracking()
                .SingleAsync(cancellationToken);

            local.LocalReader = true;
            await Db.SaveChangesAsync(cancellationToken);
            TeamId = await CreateTeamAsync("Team", cancellationToken);
            SecondTeamId = await CreateTeamAsync("Second team", cancellationToken);
        }

        private async Task<string> CreateTeamAsync(
            string name,
            CancellationToken cancellationToken
        )
        {
            var group = ScimIdentityResourceTypes.Group;
            var team = await _service.CreateAsync(
                _scope,
                group,
                Input(
                    group,
                    new JsonObject
                    {
                        ["displayName"] = name,
                        ["members"] = new JsonArray(new JsonObject { ["value"] = UserId }),
                    }),
                cancellationToken);

            return IdOf(team);
        }
    }
}
