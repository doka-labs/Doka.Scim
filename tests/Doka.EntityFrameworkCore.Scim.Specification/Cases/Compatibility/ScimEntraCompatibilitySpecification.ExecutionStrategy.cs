using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimEntraLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraCompatibilitySpecification<TServer>
{
    private const string UnconfirmedCommit = "The resource operation could not be confirmed.";

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_HostWithARetryingExecutionStrategy_Returns201AndStoresTheUser(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Retrying(Configure(database, tracking)), cancellationToken);

        // Act
        var created = await lab.SendAsync(HttpMethod.Post, "Users", Lab.User(false));

        // Assert
        var id = created
            .Body
            .GetProperty("id")
            .GetString();

        var reply = await lab.SendAsync(HttpMethod.Get, "Users/" + id);
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_TransientFailureBeforeTheCommit_StartsTheUnitAgainAndStoresOneUser(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimFirstCommandFailure(IsResourceInsert, () => new ScimTransientFailure());
        await using var lab = await Lab.StartAsync(Retrying(Configure(database, tracking), failure), cancellationToken);

        // Act
        var created = await lab.SendAsync(HttpMethod.Post, "Users", Lab.User(false));

        // Assert
        var id = created
            .Body
            .GetProperty("id")
            .GetString();

        var list = await lab.SendAsync(HttpMethod.Get, "Users");
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.Equal(2, failure.Matches);
        Assert.Equal(HttpStatusCode.OK, list.Status);
        Assert.Equal(
            1,
            list
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            id,
            list
                .Body
                .GetProperty("Resources")[0]
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Post_TransientFailureAtTheCommit_Returns500WithoutAnotherAttempt(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimTransientCommitFailure(ScimTransientCommitFailure.ProvisioningWrite);
        await using var lab = await Lab.StartAsync(Retrying(Configure(database, tracking), failure), cancellationToken);

        // Act
        var rejected = await lab.SendAsync(HttpMethod.Post, "Users", Lab.User(false));

        // Assert
        var list = await lab.SendAsync(HttpMethod.Get, "Users");
        Assert.Equal(HttpStatusCode.InternalServerError, rejected.Status);
        Assert.False(rejected.Body.TryGetProperty("scimType", out _));
        Assert.Equal(
            UnconfirmedCommit,
            rejected
                .Body
                .GetProperty("detail")
                .GetString());

        Assert.Equal(1, failure.Commits);
        Assert.Equal(
            0,
            list
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Search_HostWithARetryingExecutionStrategy_FindsTheUser(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Retrying(Configure(database, tracking)), cancellationToken);

        await lab.ArrangeAsync("user", HttpMethod.Post, "Users", Lab.User(false), HttpStatusCode.Created);

        // Act
        var list = await lab.SendAsync(HttpMethod.Get, "Users");

        // Assert
        Assert.Equal(HttpStatusCode.OK, list.Status);
        Assert.Equal(
            lab.IdOf("user"),
            list
                .Body
                .GetProperty("Resources")[0]
                .GetProperty("id")
                .GetString());
    }

    private static bool IsResourceInsert(
        string command
    ) => command.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimResources", StringComparison.Ordinal);

    private static Action<DbContextOptionsBuilder> Retrying(
        Action<DbContextOptionsBuilder> configure,
        params IInterceptor[] interceptors
    ) => options =>
    {
        configure(options);
        options.ReplaceService<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>();
        options.AddInterceptors(interceptors);
    };
}
