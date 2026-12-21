namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Source = "idp";

    protected ScimEntraUniquenessSpecification(
        TServer server
    ) : base(server) { }

    // WHY: Attribute arguments must be constants, so a decomposed spelling travels as a name and is built here from
    // its scalars; a combining mark would not be legible in the source.
    private static string Spelling(
        string name
    ) => name switch
    {
        "decomposed Cafe" => $"Cafe{(char)0x0301}",
        "decomposed ANGSTROM" => $"\u212BNGSTRO{(char)0x0308}M",
        _ => name,
    };

    [Theory]
    [DatabaseLines("Team", "TEAM")]
    [DatabaseLines("Caf\u00e9", "decomposed Cafe")]
    [DatabaseLines("Stra\u00dfe", "STRASSE")]
    [DatabaseLines("\u00c5ngstr\u00f6m", "decomposed ANGSTROM")]
    public async Task ChangeAsync_EquivalentGroupNames_RefusesActivationAndNamesBothGroups(
        int databaseLevel,
        int efLevel,
        string first,
        string secondName
    )
    {
        // Arrange
        var second = Spelling(secondName);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var one = await host.CreateAsync("Groups", ScimEntraRuleHost.Group(first), Source, cancellationToken);
        var two = await host.CreateAsync("Groups", ScimEntraRuleHost.Group(second), Source, cancellationToken);

        // Act
        var refused = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.False(refused.Accepted);
        Assert.Equal(0, refused.Revision);
        Assert.Equal(
            GroupConflicts(one, two),
            refused
                .Conflicts
                .OrderBy(item => item.ResourceId, StringComparer.Ordinal)
                .ToArray());

        Assert.Equal((false, 0), await host.StateAsync(Source, "entra", cancellationToken));
    }

    [Theory]
    [DatabaseLines("Team", "TEAM")]
    [DatabaseLines("Caf\u00e9", "decomposed Cafe")]
    [DatabaseLines("Stra\u00dfe", "STRASSE")]
    [DatabaseLines("\u00c5ngstr\u00f6m", "decomposed ANGSTROM")]
    public async Task ChangeAsync_EquivalentGroupNameRenamedBeforeActivation_AcceptsActivation(
        int databaseLevel,
        int efLevel,
        string first,
        string secondName
    )
    {
        // Arrange
        var second = Spelling(secondName);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group(first), Source, cancellationToken);
        var two = await host.CreateAsync("Groups", ScimEntraRuleHost.Group(second), Source, cancellationToken);
        await RenameGroupAsync(host, two, "renamed", cancellationToken);

        // Act
        var accepted = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.True(accepted.Accepted);
        Assert.Equal(1, accepted.Revision);
        Assert.Empty(accepted.Conflicts);
    }

    [Theory]
    [DatabaseLines("Team", "TEAM", "POST")]
    [DatabaseLines("Team", "TEAM", "PUT")]
    [DatabaseLines("Team", "TEAM", "PATCH")]
    [DatabaseLines("Caf\u00e9", "decomposed Cafe", "POST")]
    [DatabaseLines("Caf\u00e9", "decomposed Cafe", "PUT")]
    [DatabaseLines("Caf\u00e9", "decomposed Cafe", "PATCH")]
    [DatabaseLines("Stra\u00dfe", "STRASSE", "POST")]
    [DatabaseLines("Stra\u00dfe", "STRASSE", "PUT")]
    [DatabaseLines("Stra\u00dfe", "STRASSE", "PATCH")]
    [DatabaseLines("\u00c5ngstr\u00f6m", "decomposed ANGSTROM", "POST")]
    [DatabaseLines("\u00c5ngstr\u00f6m", "decomposed ANGSTROM", "PUT")]
    [DatabaseLines("\u00c5ngstr\u00f6m", "decomposed ANGSTROM", "PATCH")]
    public async Task Write_EquivalentGroupNameOnceActive_IsRejectedWithoutChangingTheGroups(
        int databaseLevel,
        int efLevel,
        string first,
        string secondName,
        string write
    )
    {
        // Arrange
        var second = Spelling(secondName);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group(first), Source, cancellationToken);
        var two = await host.CreateAsync("Groups", ScimEntraRuleHost.Group(second), Source, cancellationToken);
        await RenameGroupAsync(host, two, "renamed", cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);
        var writes = GroupNameWrites(two, second);

        // Act
        var result = await SubmitWriteAsync(host, write, writes, cancellationToken);

        // Assert
        Assert.Equal(ScimEntraRuleHost.Conflict(ScimEntraRuleHost.GroupDetail), ScimEntraRuleHost.ErrorOf(result));
        Assert.Equal("renamed", await NameAsync(host, "Groups/" + two, Source, cancellationToken));
        Assert.Equal(2, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines("resume", "r\u00e9sum\u00e9")]
    [DatabaseLines("Team", "Team ")]
    [DatabaseLines("A", "\uff21")]
    [DatabaseLines("Strasse", "Strase")]
    public async Task ChangeAsync_DistinctGroupNames_AcceptsActivation(
        int databaseLevel,
        int efLevel,
        string first,
        string second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group(first), Source, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group(second), Source, cancellationToken);

        // Act
        var accepted = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.True(accepted.Accepted);
        Assert.Equal(1, accepted.Revision);
        Assert.Empty(accepted.Conflicts);
    }

    [Theory]
    [DatabaseLines("resume", "r\u00e9sum\u00e9", "POST", HttpStatusCode.Created)]
    [DatabaseLines("resume", "r\u00e9sum\u00e9", "PUT", HttpStatusCode.OK)]
    [DatabaseLines("resume", "r\u00e9sum\u00e9", "PATCH", HttpStatusCode.OK)]
    [DatabaseLines("Team", "Team ", "POST", HttpStatusCode.Created)]
    [DatabaseLines("Team", "Team ", "PUT", HttpStatusCode.OK)]
    [DatabaseLines("Team", "Team ", "PATCH", HttpStatusCode.OK)]
    [DatabaseLines("A", "\uff21", "POST", HttpStatusCode.Created)]
    [DatabaseLines("A", "\uff21", "PUT", HttpStatusCode.OK)]
    [DatabaseLines("A", "\uff21", "PATCH", HttpStatusCode.OK)]
    [DatabaseLines("Strasse", "Strase", "POST", HttpStatusCode.Created)]
    [DatabaseLines("Strasse", "Strase", "PUT", HttpStatusCode.OK)]
    [DatabaseLines("Strasse", "Strase", "PATCH", HttpStatusCode.OK)]
    public async Task Write_DistinctGroupNameOnceActive_IsAcceptedAndStored(
        int databaseLevel,
        int efLevel,
        string first,
        string second,
        string write,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group(first), Source, cancellationToken);
        var two = await host.CreateAsync("Groups", ScimEntraRuleHost.Group(second), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);
        await host.SendAsync(
            HttpMethod.Delete,
            "Groups/" + two,
            null,
            HttpStatusCode.NoContent,
            Source,
            cancellationToken);

        var recreated = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("renamed"), Source, cancellationToken);
        var writes = GroupNameWrites(recreated, second);

        // Act
        var (status, body) = await SubmitWriteAsync(host, write, writes, cancellationToken);

        // Assert
        Assert.Equal(expected, status);
        Assert.Equal(
            second,
            body
                .GetProperty("displayName")
                .GetString());

        var path = "Groups/"
            + body
                .GetProperty("id")
                .GetString();

        Assert.Equal(second, await NameAsync(host, path, Source, cancellationToken));
    }

    // WHY: Deactivating and then reactivating the profile is one sequence; the contract is that distinct group names
    // let both changes pass at the next profile revision.
    [Theory]
    [DatabaseLines("resume", "r\u00e9sum\u00e9")]
    [DatabaseLines("Team", "Team ")]
    [DatabaseLines("A", "\uff21")]
    [DatabaseLines("Strasse", "Strase")]
    public async Task ChangeAsync_DeactivationAndReactivationWithDistinctGroupNames_AreAccepted(
        int databaseLevel,
        int efLevel,
        string first,
        string second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(Source);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group(first), Source, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group(second), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var deactivated = await host.ChangeAsync(admin, "entra", 1, false, cancellationToken);
        var reactivated = await host.ChangeAsync(admin, "entra", 2, true, cancellationToken);

        // Assert
        Assert.True(deactivated.Accepted);
        Assert.True(reactivated.Accepted);
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_SomeConflictingResourcesConcealed_NamesOnlyTheInspectableResources(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var (one, two, user) = await CreateConflictingResourcesAsync(host, cancellationToken);
        host.Grants.Concealed[two] = true;

        // Act
        var partial = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.False(partial.Accepted);
        Assert.Equal(
            [
                new ScimEntraConflictResource(ScimEntraConflict.GroupDisplayName, one),
                new ScimEntraConflictResource(ScimEntraConflict.UserWorkEmails, user),
            ],
            partial.Conflicts);

        Assert.All(partial.Conflicts, item => Assert.Equal(nameof(ScimEntraConflictResource), item.ToString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_AllConflictingResourcesConcealed_RefusesActivationWithoutNamingAnyResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        var (one, two, user) = await CreateConflictingResourcesAsync(host, cancellationToken);
        host.Grants.Concealed[one] = true;
        host.Grants.Concealed[two] = true;
        host.Grants.Concealed[user] = true;

        // Act
        var silent = await host.ChangeAsync(ScimEntraRuleHost.Admin(Source), "entra", 0, true, cancellationToken);

        // Assert
        Assert.False(silent.Accepted);
        Assert.Equal(0, silent.Revision);
        Assert.Empty(silent.Conflicts);
        Assert.Equal((false, 0), await host.StateAsync(Source, "entra", cancellationToken));
    }

    private static async Task<ScimEntraRuleHost> StartHostAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    ) => await StartHostAsync(database, ScimEntraRuleHost.Setup.Complete, cancellationToken);

    private static async Task<ScimEntraRuleHost> StartHostAsync(
        ScimTestDatabase database,
        ScimEntraRuleHost.Setup setup,
        CancellationToken cancellationToken
    ) => await ScimEntraRuleHost.StartAsync(options => database.UseHost(options), setup, cancellationToken);

    /// <summary>Activates the profile of the source as an arranged step; a refused activation fails the test.</summary>
    private static async Task ActivateAsync(
        ScimEntraRuleHost host,
        string source,
        CancellationToken cancellationToken
    )
    {
        var change = await host.ChangeAsync(ScimEntraRuleHost.Admin(source), "entra", 0, true, cancellationToken);
        if (!change.Accepted)
        {
            throw new InvalidOperationException("The arranged profile activation was refused.");
        }
    }

    private static async Task<(string One, string Two, string User)> CreateConflictingResourcesAsync(
        ScimEntraRuleHost host,
        CancellationToken cancellationToken
    )
    {
        var one = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);
        var two = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("TEAM"), Source, cancellationToken);
        var user = await host.CreateAsync("Users", ScimEntraRuleHost.User("demo", TwoWork), Source, cancellationToken);

        return (one, two, user);
    }

    private static async Task RenameGroupAsync(
        ScimEntraRuleHost host,
        string id,
        string name,
        CancellationToken cancellationToken
    ) => await host.SendAsync(
        HttpMethod.Put,
        "Groups/" + id,
        ScimEntraRuleHost.Group(name),
        HttpStatusCode.OK,
        Source,
        cancellationToken);

    private static EntraWrites GroupNameWrites(
        string id,
        string name
    ) => new(
        "Groups",
        id,
        ScimEntraRuleHost.Group(name),
        ScimEntraRuleHost.Group(name),
        ScimEntraRuleHost.Patch("replace", "displayName", JsonSerializer.Serialize(name)));

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SubmitWriteAsync(
        ScimEntraRuleHost host,
        string write,
        EntraWrites writes,
        CancellationToken cancellationToken
    ) => write switch
    {
        "POST" => await host.SubmitAsync(HttpMethod.Post, writes.Collection, writes.Created, Source, cancellationToken),
        "PUT" => await host.SubmitAsync(HttpMethod.Put, writes.Path, writes.Replaced, Source, cancellationToken),
        "PATCH" => await host.SubmitAsync(HttpMethod.Patch, writes.Path, writes.Patch, Source, cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(write), write, "Unknown write."),
    };

    private static ScimEntraConflictResource[] GroupConflicts(
        params string[] ids
    ) => ids
        .Order(StringComparer.Ordinal)
        .Select(id => new ScimEntraConflictResource(ScimEntraConflict.GroupDisplayName, id))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static async Task<string?> NameAsync(
        ScimEntraRuleHost host,
        string path,
        string actor,
        CancellationToken cancellationToken
    ) => (await host.SendAsync(HttpMethod.Get, path, null, HttpStatusCode.OK, actor, cancellationToken))
        .GetProperty("displayName")
        .GetString();

    private static async Task<int> CountAsync(
        ScimEntraRuleHost host,
        string collection,
        string actor,
        CancellationToken cancellationToken
    ) => (await host.SendAsync(
            HttpMethod.Get,
            collection + "?startIndex=1&count=1",
            null,
            HttpStatusCode.OK,
            actor,
            cancellationToken))
        .GetProperty("totalResults")
        .GetInt32();

    /// <summary>The three writes that carry one value: a new resource, a replacement and a patch.</summary>
    private sealed record EntraWrites(
        string Collection,
        string Id,
        string Created,
        string Replaced,
        string Patch
    )
    {
        internal string Path => Collection + "/" + Id;
    }
}
