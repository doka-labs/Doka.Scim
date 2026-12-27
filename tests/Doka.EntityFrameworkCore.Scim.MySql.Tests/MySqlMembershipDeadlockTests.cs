using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// The answer to a group creation whose membership insert ends as a deadlock victim, with and without a retrying host
/// strategy.
/// </summary>
public sealed class MySqlMembershipDeadlockTests
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "directory");
    private readonly MySqlServer _server;

    public MySqlMembershipDeadlockTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task CreateAsync_DeadlockWithoutARetryingStrategy_Returns503AfterOneAttemptAndStoresNoGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateFreshAsync(0, 0, cancellationToken);
        var deadlock = new MembershipDeadlock();
        await using var context = new DbContext(Options(database, deadlock, false));
        await context.Database.EnsureCreatedAsync(cancellationToken);
        var store = Store(context);
        var user = await store.CreateUserAsync(s_scope, new ScimUserCreate("member"), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => CreateGroupAsync(store, user.Id, cancellationToken));

        // Assert
        var busy = Assert.IsAssignableFrom<ScimProtocolException>(failure);
        Assert.Equal((503, "The provisioning inventory is busy."), (busy.Status, busy.Message));
        Assert.Equal(1, deadlock.Inserts);
        Assert.Equal(0, await CountGroupsAsync(database, cancellationToken));
    }

    [Fact]
    public async Task CreateAsync_DeadlockUnderARetryingStrategy_StoresTheGroupInTheSecondAttempt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateFreshAsync(0, 0, cancellationToken);
        var deadlock = new MembershipDeadlock();
        await using var context = new DbContext(Options(database, deadlock, true));
        await context.Database.EnsureCreatedAsync(cancellationToken);
        var store = Store(context);
        var user = await store.CreateUserAsync(s_scope, new ScimUserCreate("member"), cancellationToken);

        // Act
        await CreateGroupAsync(store, user.Id, cancellationToken);

        // Assert
        Assert.Equal(2, deadlock.Inserts);
        Assert.Equal(1, await CountGroupsAsync(database, cancellationToken));
    }

    private DbContextOptions Options(
        ScimTestDatabase database,
        MembershipDeadlock deadlock,
        bool retrying
    ) => new DbContextOptionsBuilder()
        .UseMySql(
            database.ConnectionString,
            _server.Version,
            options =>
            {
                options.UseScim();
                if (retrying)
                {
                    options.EnableRetryOnFailure();
                }
            })
        .UseScimStore()
        .AddInterceptors(deadlock)
        .Options;

    private static EfScimStore<DbContext> Store(
        DbContext context
    ) => new(context, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static Task<ScimResourceSnapshot> CreateGroupAsync(
        EfScimStore<DbContext> store,
        string member,
        CancellationToken cancellationToken
    )
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimMembershipPatchValues.Groups.BaseSchema.Id),
                ["displayName"] = "team",
                ["members"] = new JsonArray(new JsonObject { ["value"] = member }),
            });

        return store.CreateAsync(
            s_scope,
            ScimMembershipPatchValues.Groups,
            ScimResourceInputValidator.Parse(body, ScimMembershipPatchValues.Groups),
            cancellationToken);
    }

    private async Task<int> CountGroupsAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var reader = new DbContext(Options(database, new MembershipDeadlock(), false));

        return await reader
            .Set<ScimResourceRecord>()
            .CountAsync(row => row.ResourceType == ScimMembershipPatchValues.Groups.Name, cancellationToken);
    }

    /// <summary>Lets the server end the first membership insert with its own deadlock error 1213.</summary>
    private sealed class MembershipDeadlock : DbCommandInterceptor
    {
        private int _inserts;

        internal int Inserts => _inserts;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Fail(command);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Fail(command);

            return ValueTask.FromResult(result);
        }

        private void Fail(
            DbCommand command
        )
        {
            if (!command
                    .CommandText
                    .TrimStart()
                    .StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)
                || !command.CommandText.Contains("ScimGroupMembers`", StringComparison.Ordinal)
                || Interlocked.Increment(ref _inserts) != 1)
            {
                return;
            }

            command.CommandText = "SIGNAL SQLSTATE '40001' SET MYSQL_ERRNO = 1213, MESSAGE_TEXT = 'Deadlock found'";
        }
    }
}
