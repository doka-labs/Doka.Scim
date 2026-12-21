using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// Two new inventories that save their first memberships at the same time, under a host that enables
/// <c>EnableRetryOnFailure</c>.
/// </summary>
/// <remarks>
/// The membership save locks index ranges and gaps before it inserts; in the hash-ordered resource index and at the end
/// of the edge index they can reach rows of the other inventory. The second save then waits on the first one, or one
/// of them ends as a deadlock victim that the host strategy runs again.
/// </remarks>
public sealed class MySqlFirstMembershipRaceTests
{
    private static readonly ScimProvisioningScope s_first = new("tenant", "first", "directory");
    private static readonly ScimProvisioningScope s_second = new("tenant", "second", "directory");
    private readonly MySqlServer _server;

    public MySqlFirstMembershipRaceTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task CreateAsync_TwoNewInventoriesSaveTheirFirstMembershipsTogether_SavesBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateFreshAsync(0, 0, cancellationToken);
        var gate = new ScimDecisionGate();
        var hold = new ScimCommandHold(IsMembershipInsert, gate, lockingReads: true);
        await using (var setup = new DbContext(Options(database)))
        {
            await setup.Database.EnsureCreatedAsync(cancellationToken);
        }

        await using var firstContext = new DbContext(Options(database, hold));
        await using var secondContext = new DbContext(Options(database));
        await using var observer = new DbContext(Options(database));
        var first = Store(firstContext);
        var second = Store(secondContext);
        var firstUser = await CreateUserAsync(first, s_first, cancellationToken);
        var secondUser = await CreateUserAsync(second, s_second, cancellationToken);
        hold.Start();

        // Act
        var firstGroup = CreateGroupAsync(first, s_first, firstUser, cancellationToken);
        await Task.WhenAny(hold.Holding, firstGroup);
        Arranged(hold.Holding.IsCompleted, "the first unit is held before its membership save");
        var secondGroup = CreateGroupAsync(second, s_second, secondUser, cancellationToken);
        await ScimLockWait.BlockedOrDoneAsync(observer, secondGroup, cancellationToken);
        Arranged(!secondGroup.IsCompleted, "the second unit waits on the lock of the first unit");
        gate.Reach();
        var groups = await Task.WhenAll(firstGroup, secondGroup);

        // Assert
        await using var reader = new DbContext(Options(database));
        var store = Store(reader);
        Assert.Equal(
            (groups[0], groups[1]),
            (await GroupOfAsync(store, s_first, firstUser, cancellationToken),
                await GroupOfAsync(store, s_second, secondUser, cancellationToken)));
    }

    private DbContextOptions Options(
        ScimTestDatabase database,
        params IInterceptor[] interceptors
    ) => new DbContextOptionsBuilder()
        .UseMySql(
            database.ConnectionString,
            _server.Version,
            options => options
                .UseScim()
                .EnableRetryOnFailure())
        .UseScimStore()
        .AddInterceptors(interceptors)
        .Options;

    private static EfScimStore<DbContext> Store(
        DbContext context
    ) => new(context, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static bool IsMembershipInsert(
        string command
    ) => command
            .TrimStart()
            .StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimGroupMembers`", StringComparison.Ordinal);

    private static void Arranged(
        bool condition,
        string expectation
    )
    {
        if (!condition)
        {
            throw new InvalidOperationException("The arranged step did not hold: " + expectation);
        }
    }

    private static async Task<string> CreateUserAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    ) => (await store.CreateUserAsync(scope, new ScimUserCreate("member"), cancellationToken)).Id;

    private static async Task<string> CreateGroupAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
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

        var created = await store.CreateAsync(
            scope,
            ScimMembershipPatchValues.Groups,
            ScimResourceInputValidator.Parse(body, ScimMembershipPatchValues.Groups),
            cancellationToken);

        return created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created group has no id.");
    }

    private static async Task<string?> GroupOfAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
        string user,
        CancellationToken cancellationToken
    )
    {
        var snapshot = await store.GetAsync(scope, ScimMembershipPatchValues.Users, user, cancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        return snapshot.Resource.TryGetProperty("groups", out var groups)
            ? groups
                .EnumerateArray()
                .Single()
                .GetProperty("value")
                .GetString()
            : null;
    }
}
