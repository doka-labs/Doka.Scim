using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTypedAttributeSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CustomListWithMultiValuedIdentity_RoundTripsThroughTheResourceStore(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);

        // Act
        var id = await CreateRoutesAsync(database, connection, cancellationToken);

        // Assert
        var saved = await ReadRoutesAsync(database, connection, id, cancellationToken);
        Assert.NotNull(saved);
        Assert.True(
            JsonElement.DeepEquals(
                RouteFixture
                    .Input()
                    .WritableAttributes
                    .GetProperty("routes"),
                saved.Resource.GetProperty("routes")));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ReorderedRoutesWithoutTheImmutableSerial_KeepsEachRouteWithItsIdentity(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        var id = await CreateRoutesAsync(database, connection, cancellationToken);
        var saved = await ReadExistingRoutesAsync(database, connection, id, cancellationToken);

        // Act
        await using (var db = Context(database, connection))
        {
            await RouteStore(db)
                .ReplaceAsync(
                    RouteFixture.Scope,
                    RouteFixture.Type,
                    id,
                    RouteFixture.Reordered(),
                    null,
                    cancellationToken);
        }

        // Assert
        var replaced = await ReadRoutesAsync(database, connection, id, cancellationToken);
        Assert.NotNull(replaced);
        var routes = replaced.Resource.GetProperty("routes");
        Assert.True(
            JsonElement.DeepEquals(
                saved
                    .Resource
                    .GetProperty("routes")[1],
                routes[0]));

        Assert.True(
            JsonElement.DeepEquals(
                saved
                    .Resource
                    .GetProperty("routes")[0],
                routes[1]));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AddedRoutesMatchingAnExistingIdentityIgnoringCase_AppendOnlyTheNewRoute(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        var id = await CreateRoutesAsync(database, connection, cancellationToken);
        var replaced = await ReplaceWithReorderedRoutesAsync(database, connection, id, cancellationToken);

        // Act
        var patched = await PatchRoutesAsync(database, connection, id, RouteFixture.Addition, cancellationToken);

        // Assert
        Assert.Equal(replaced.Revision + 1, patched.Revision);
        var committed = await ReadRoutesAsync(database, connection, id, cancellationToken);
        Assert.NotNull(committed);
        AssertAddedRoutes(replaced.Resource.GetProperty("routes"), committed.Resource.GetProperty("routes"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ReplayedAddition_KeepsTheRevisionAndTheRoutes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        var id = await CreateRoutesAsync(database, connection, cancellationToken);
        var replaced = await ReplaceWithReorderedRoutesAsync(database, connection, id, cancellationToken);
        var patched = await PatchRoutesAsync(database, connection, id, RouteFixture.Addition, cancellationToken);

        // Act
        var replay = await PatchRoutesAsync(database, connection, id, RouteFixture.Addition, cancellationToken);

        // Assert
        Assert.Equal(patched.Revision, replay.Revision);
        var committed = await ReadRoutesAsync(database, connection, id, cancellationToken);
        Assert.NotNull(committed);
        AssertAddedRoutes(replaced.Resource.GetProperty("routes"), committed.Resource.GetProperty("routes"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FilteredRemovalOfTheAddedRoute_RestoresTheReplacedRoutes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = await OpenAsync(database, cancellationToken);
        var id = await CreateRoutesAsync(database, connection, cancellationToken);
        var replaced = await ReplaceWithReorderedRoutesAsync(database, connection, id, cancellationToken);
        var patched = await PatchRoutesAsync(database, connection, id, RouteFixture.Addition, cancellationToken);

        // Act
        await PatchRoutesAsync(database, connection, id, RouteFixture.Removal, cancellationToken);

        // Assert
        var remaining = await ReadRoutesAsync(database, connection, id, cancellationToken);
        Assert.NotNull(remaining);
        Assert.Equal(patched.Revision + 1, remaining.Revision);
        Assert.True(
            JsonElement.DeepEquals(replaced.Resource.GetProperty("routes"), remaining.Resource.GetProperty("routes")));
    }

    private static void AssertAddedRoutes(
        JsonElement replacedRoutes,
        JsonElement entries
    )
    {
        Assert.Equal(3, entries.GetArrayLength());
        Assert.True(JsonElement.DeepEquals(replacedRoutes[0], entries[0]));
        Assert.True(JsonElement.DeepEquals(replacedRoutes[1], entries[1]));
        Assert.Equal(
            "North",
            entries[2]
                .GetProperty("value")[0]
                .GetString());

        Assert.Equal(
            "C",
            entries[2]
                .GetProperty("serial")
                .GetString());
    }

    private static EfScimStore<DbContext> RouteStore(
        DbContext db
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static async Task<string> CreateRoutesAsync(
        ScimTestDatabase database,
        DbConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using var db = Context(database, connection);
        var created = await RouteStore(db)
            .CreateAsync(RouteFixture.Scope, RouteFixture.Type, RouteFixture.Input(), cancellationToken);

        return Assert.IsType<string>(
            created
                .Resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private static async Task<ScimResourceSnapshot?> ReadRoutesAsync(
        ScimTestDatabase database,
        DbConnection connection,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var db = Context(database, connection);

        return await RouteStore(db)
            .GetAsync(RouteFixture.Scope, RouteFixture.Type, id, cancellationToken);
    }

    private static async Task<ScimResourceSnapshot> ReadExistingRoutesAsync(
        ScimTestDatabase database,
        DbConnection connection,
        string id,
        CancellationToken cancellationToken
    ) => await ReadRoutesAsync(database, connection, id, cancellationToken)
        ?? throw new InvalidOperationException("The arranged route resource is missing.");

    private static async Task<ScimResourceSnapshot> ReplaceWithReorderedRoutesAsync(
        ScimTestDatabase database,
        DbConnection connection,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using (var db = Context(database, connection))
        {
            await RouteStore(db)
                .ReplaceAsync(
                    RouteFixture.Scope,
                    RouteFixture.Type,
                    id,
                    RouteFixture.Reordered(),
                    null,
                    cancellationToken);
        }

        return await ReadExistingRoutesAsync(database, connection, id, cancellationToken);
    }

    private static async Task<ScimResourceSnapshot> PatchRoutesAsync(
        ScimTestDatabase database,
        DbConnection connection,
        string id,
        string patch,
        CancellationToken cancellationToken
    )
    {
        await using var db = Context(database, connection);

        return await RouteStore(db)
            .PatchAsync(
                RouteFixture.Scope,
                RouteFixture.Type,
                id,
                ScimPatchParser.Parse(Encoding.UTF8.GetBytes(patch), RouteFixture.Type),
                null,
                cancellationToken);
    }
}

file static class RouteFixture
{
    internal const string Addition = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"routes","value":[
            {"type":"WORK","value":["east","WEST"],"serial":"B"},{"type":"work","value":["North"],"serial":"C"}]}]}
        """;

    internal const string Removal = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"remove",
        "path":"routes[value eq \"north\"]"}]}
        """;

    internal static readonly ScimResourceTypeDefinition Type = new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:Entry",
            "Entry",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition("value", ScimAttributeType.Text, multiValued: true),
                        new ScimAttributeDefinition(
                            "serial",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.Immutable),
                    ]),
            ]));

    internal static readonly ScimProvisioningScope Scope = new(
        "tenant",
        "feed",
        "actor",
        serviceBase: new Uri("https://scim.example/v2/"));

    internal static ScimResourceInput Input() => ScimResourceInputValidator.Parse(
        """
            {"schemas":["urn:example:Entry"],"routes":[{"type":"work","value":["West","East"],"serial":"A"},
            {"type":"work","value":["East","West"],"serial":"B"}]}
            """u8.ToArray(),
        Type);

    internal static ScimResourceInput Reordered() => ScimResourceInputValidator.Parse(
        """
            {"schemas":["urn:example:Entry"],"routes":[{"type":"work","value":["East","West"]},{"type":"work",
            "value":["West","East"]}]}
            """u8.ToArray(),
        Type);
}
