namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The resource store of a host context with its own inventory on the engine of the test application.
/// </summary>
public abstract partial class ScimAdapterSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAdapterSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task Model_ConfiguredHost_MapsUsersToThePrefixedTable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();

        // Act
        var table = scope
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Model
            .FindEntityType(typeof(ScimUser))
            ?.GetTableName();

        // Assert
        Assert.Equal("Org_ScimUsers", table);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_UserWithNulCharacters_ReturnsTheStoredValues(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var resource = await store.GetAsync(
            ScimAdapterValues.Grant,
            ScimIdentityResourceTypes.User,
            id,
            cancellationToken);

        // Assert
        Assert.NotNull(resource);
        Assert.Equal(
            "Alice",
            resource
                .Resource
                .GetProperty("name")
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "ref\0one",
            resource
                .Resource
                .GetProperty("externalId")
                .GetString());

        Assert.Equal(
            "Al\0ice",
            resource
                .Resource
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterWithNulCharacters_FindsTheUserIgnoringTheDisplayNameCase(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var search = new EfScimIdentitySearch<ScimAdapterContext>(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            new ScimUserNamePreparation());

        // Act
        var page = await search.SearchAsync(NulSearch(), cancellationToken);

        // Assert
        var result = Assert.Single(page.Resources);
        Assert.Equal("ref\0one", result.ExternalId);
        Assert.Equal("Al\0ice", result.DisplayName);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_ReadPolicyWithoutUserName_ReturnsTheUserWithoutTheUserName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var identities = scope.ServiceProvider.GetRequiredService<IScimResourceStore>();

        // Act
        var receipt = await identities.GetUserAsync(
            ScimAdapterValues.Grant.WithReadPolicy((_, path) => path != "userName"),
            id,
            cancellationToken);

        // Assert
        Assert.NotNull(receipt);
        Assert.Equal(id, receipt.Id);
        Assert.Null(receipt.UserName);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_ReadPolicyWithoutTheVersion_ReturnsNull(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var identities = scope.ServiceProvider.GetRequiredService<IScimResourceStore>();
        var limited = ScimAdapterValues
            .Grant
            .WithReadPolicy((_, path) => path != "userName")
            .WithReadPolicy((_, path) => path != "meta.version");

        // Act
        var receipt = await identities.GetUserAsync(limited, id, cancellationToken);

        // Assert
        Assert.Null(receipt);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_FullReadPolicy_ReturnsTheUserName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var identities = scope.ServiceProvider.GetRequiredService<IScimResourceStore>();

        // Act
        var receipt = await identities.GetUserAsync(ScimAdapterValues.Grant, id, cancellationToken);

        // Assert
        Assert.Equal("Alice", receipt?.UserName);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_UserOfAnotherSource_ReturnsNull(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var resource = await store.GetAsync(
            new ScimProvisioningScope("tenant", "different", "host"),
            ScimIdentityResourceTypes.User,
            id,
            cancellationToken);

        // Assert
        Assert.Null(resource);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RepresentationWithoutExternalId_RemovesTheExternalId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var replaced = await store.ReplaceAsync(
            ScimAdapterValues.Grant,
            ScimIdentityResourceTypes.User,
            id,
            Replacement(),
            null,
            cancellationToken);

        // Assert
        Assert.False(replaced.Resource.TryGetProperty("externalId", out _));
        Assert.Equal(
            "after",
            replaced
                .Resource
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnReplacedValues_FindsNoUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        await store.ReplaceAsync(
            ScimAdapterValues.Grant,
            ScimIdentityResourceTypes.User,
            id,
            Replacement(),
            null,
            cancellationToken);

        var search = new EfScimIdentitySearch<ScimAdapterContext>(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            new ScimUserNamePreparation());

        // Act
        var page = await search.SearchAsync(NulSearch(), cancellationToken);

        // Assert
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_StoredUser_RemovesTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        await store.DeleteAsync(ScimAdapterValues.Grant, ScimIdentityResourceTypes.User, id, null, cancellationToken);

        // Assert
        Assert.Null(
            await store.GetAsync(ScimAdapterValues.Grant, ScimIdentityResourceTypes.User, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_CreatedAndReplacedUser_JournalsThreeRevisionsOfTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        await store.ReplaceAsync(
            ScimAdapterValues.Grant,
            ScimIdentityResourceTypes.User,
            id,
            Replacement(),
            null,
            cancellationToken);

        // Act
        await store.DeleteAsync(ScimAdapterValues.Grant, ScimIdentityResourceTypes.User, id, null, cancellationToken);

        // Assert
        var changes = await scope
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .Where(entry => entry.TenantId == ScimAdapterValues.Grant.TenantId
                && entry.SourceId == ScimAdapterValues.Grant.SourceId)
            .OrderBy(entry => entry.Revision)
            .Select(entry => new
            {
                entry.ResourceId,
                entry.Operation,
                entry.Revision,
            })
            .ToListAsync(cancellationToken);

        Assert.Equal(["create", "replace", "delete"], changes.Select(entry => entry.Operation));
        Assert.Equal([1L, 2L, 3L], changes.Select(entry => entry.Revision));
        Assert.All(changes, entry => Assert.Equal(id, entry.ResourceId));
    }

    private static async Task<string> CreateAliceAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var scope = host.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        var input = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice",
                "name":{"givenName":"Alice"},
                "externalId":"ref\u0000one","displayName":"Al\u0000ice"}
                """u8.ToArray(),
            ScimIdentityResourceTypes.User);

        var user = await service.CreateAsync(
            ScimAdapterValues.Grant,
            ScimIdentityResourceTypes.User,
            input,
            cancellationToken);

        return user
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created user has no id.");
    }

    private static ScimResourceInput Replacement() => ScimResourceInputValidator.Parse(
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice","displayName":"after"}"""u8
            .ToArray(),
        ScimIdentityResourceTypes.User);

    private static ScimIdentitySearchRequest NulSearch() => new(
        ScimAdapterValues.Grant,
        ScimIdentityResourceTypes.User,
        ParseFilter(
            "externalId eq "
            + JsonSerializer.Serialize("ref\0one")
            + " and displayName eq "
            + JsonSerializer.Serialize("al\0ice")),
        "displayName",
        false,
        1,
        2,
        true,
        null,
        (_, _) => true,
        null);

    private static ScimFilter ParseFilter(
        string text
    ) => ScimFilterParser.TryParse(text, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The filter of the case does not parse.");
}
