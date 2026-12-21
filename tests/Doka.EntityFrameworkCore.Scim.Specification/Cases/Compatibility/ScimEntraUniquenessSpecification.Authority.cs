namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer>
{
    private const string GeneralDetail = "The resource conflicts with a rule of the active compatibility profile.";
    private const string NoPolicyDetail = "The compatibility conflict policy is unavailable.";

    [Theory]
    [DatabaseLines]
    public async Task Post_GroupConflictWhenTheAuthorityDisclosesNoDetail_KeepsTheConflictStatusAndErrorType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostWithActiveTeamAsync(database, cancellationToken);
        host.Grants.DisclosesDetail = false;

        // Act
        var group = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("TEAM"),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimEntraRuleHost.Error(HttpStatusCode.Conflict, "uniqueness", GeneralDetail),
            ScimEntraRuleHost.ErrorOf(group));

        Assert.Equal(1, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_UserRuleErrorWhenTheAuthorityDisclosesNoDetail_KeepsTheInvalidValueStatusAndErrorType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostWithActiveTeamAsync(database, cancellationToken);
        host.Grants.DisclosesDetail = false;

        // Act
        var user = await host.SubmitAsync(
            HttpMethod.Post,
            "Users",
            ScimEntraRuleHost.User("demo", TwoWork),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimEntraRuleHost.Error(HttpStatusCode.BadRequest, "invalidValue", GeneralDetail),
            ScimEntraRuleHost.ErrorOf(user));

        Assert.Equal(0, await CountAsync(host, "Users", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_GroupConflictOnProviderWithoutProfileAuthority_IsUnavailableAndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = await StartHostWithActiveTeamAsync(database, cancellationToken);
        await using var host = await StartHostAsync(
            database,
            ScimEntraRuleHost.Setup.SecondHostWithoutAuthority,
            cancellationToken);

        // Act
        var group = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("TEAM"),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimEntraRuleHost.Error(HttpStatusCode.ServiceUnavailable, null, NoPolicyDetail),
            ScimEntraRuleHost.ErrorOf(group));

        Assert.Equal(1, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_UserRuleErrorOnProviderWithoutProfileAuthority_IsUnavailableAndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = await StartHostWithActiveTeamAsync(database, cancellationToken);
        await using var host = await StartHostAsync(
            database,
            ScimEntraRuleHost.Setup.SecondHostWithoutAuthority,
            cancellationToken);

        // Act
        var user = await host.SubmitAsync(
            HttpMethod.Post,
            "Users",
            ScimEntraRuleHost.User("demo", TwoWork),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimEntraRuleHost.Error(HttpStatusCode.ServiceUnavailable, null, NoPolicyDetail),
            ScimEntraRuleHost.ErrorOf(user));

        Assert.Equal(0, await CountAsync(host, "Users", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_GroupWithoutRuleConflictOnProviderWithoutProfileAuthority_IsStored(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = await StartHostWithActiveTeamAsync(database, cancellationToken);
        await using var host = await StartHostAsync(
            database,
            ScimEntraRuleHost.Setup.SecondHostWithoutAuthority,
            cancellationToken);

        // Act
        var (status, _) = await host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("Crew"),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(2, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_UserWithoutRuleConflictOnProviderWithoutProfileAuthority_IsStored(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = await StartHostWithActiveTeamAsync(database, cancellationToken);
        await using var host = await StartHostAsync(
            database,
            ScimEntraRuleHost.Setup.SecondHostWithoutAuthority,
            cancellationToken);

        // Act
        var (status, _) = await host.SubmitAsync(
            HttpMethod.Post,
            "Users",
            ScimEntraRuleHost.User("demo", OneWork),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(1, await CountAsync(host, "Users", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Put_GroupWithoutRuleConflictOnProviderWithoutProfileAuthority_IsStored(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = await StartHostWithActiveTeamAsync(database, cancellationToken);
        await using var host = await StartHostAsync(
            database,
            ScimEntraRuleHost.Setup.SecondHostWithoutAuthority,
            cancellationToken);

        var group = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Crew"), Source, cancellationToken);

        // Act
        var (status, _) = await host.SubmitAsync(
            HttpMethod.Put,
            "Groups/" + group,
            ScimEntraRuleHost.Group("Crew two"),
            Source,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Crew two", await NameAsync(host, "Groups/" + group, Source, cancellationToken));
        Assert.Equal(2, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task QueueAsync_WriteThatViolatesARule_IsAcceptedAndCompletesWithTheRuleError(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostWithActiveTeamAsync(
            database,
            ScimEntraRuleHost.Setup.QueuedWrites,
            cancellationToken);

        // Act
        // WHY: Acceptance does not evaluate the rule; the conflict exists already and is found at execution.
        var refused = await host.QueueAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("TEAM"),
            Source,
            cancellationToken);

        var conflict = await host.CompletionAsync(refused, Source, cancellationToken);

        // Assert
        AssertStatus("409", conflict);
        Assert.Equal(
            ("409", "uniqueness", ScimEntraRuleHost.GroupDetail),
            ScimEntraRuleHost.ErrorBody(conflict.GetProperty("response")));

        Assert.Equal(1, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task QueueAsync_WriteWithoutRuleConflictBesideAnActiveProfile_CompletesAsCreated(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostWithActiveTeamAsync(
            database,
            ScimEntraRuleHost.Setup.QueuedWrites,
            cancellationToken);

        // Act
        var stored = await host.QueueAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("Crew"),
            Source,
            cancellationToken);

        var created = await host.CompletionAsync(stored, Source, cancellationToken);

        // Assert
        AssertStatus("201", created);
        Assert.Equal(2, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    private static Task<ScimEntraRuleHost> StartHostWithActiveTeamAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    ) => StartHostWithActiveTeamAsync(database, ScimEntraRuleHost.Setup.Complete, cancellationToken);

    /// <summary>Starts a host whose source holds the group Team and has the profile active.</summary>
    private static async Task<ScimEntraRuleHost> StartHostWithActiveTeamAsync(
        ScimTestDatabase database,
        ScimEntraRuleHost.Setup setup,
        CancellationToken cancellationToken
    )
    {
        var host = await StartHostAsync(database, setup, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        return host;
    }
}
