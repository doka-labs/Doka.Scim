namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines("GET")]
    [DatabaseLines("POST")]
    [DatabaseLines("DELETE")]
    [DatabaseLines("PUT")]
    public async Task SendAsync_ThroughTheChangedCustomEndpoint_Returns503(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var id = IdOf(await CreateTeamAsync(rig));

        // Act
        var error = await Record.ExceptionAsync(() => SendThroughRenamedAsync(rig, operation, id));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("GET")]
    [DatabaseLines("POST")]
    [DatabaseLines("DELETE")]
    [DatabaseLines("PUT")]
    public async Task SendAsync_ThroughTheChangedCustomEndpoint_KeepsTheInventoryOfTheOriginalEndpoint(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var id = IdOf(await CreateTeamAsync(rig));

        // Act
        _ = await Record.ExceptionAsync(() => SendThroughRenamedAsync(rig, operation, id));

        // Assert
        Assert.NotNull(
            await rig.Store.GetAsync(EfScimStoreValues.TeamsScope, EfScimStoreValues.Teams, id, TestCancellationToken));

        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task ReadCompact_UnderAChangedServiceBase_Returns503WithoutTouchingTheCurrentTransaction(
        int databaseLevel,
        int efLevel,
        bool group,
        bool existingTransaction
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var resource = await CreateBoundCompactAsync(rig, group);
        await using var transaction = await BeginHostTransactionAsync(rig, existingTransaction);

        // Act
        var error = await Record.ExceptionAsync(() => ReadBoundCompactAsync(rig, group, resource.Id, "/scim/v2"));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Same(transaction, rig.Db.Database.CurrentTransaction);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task ReadCompact_UnderTheConfiguredServiceBaseAfterARefusedRead_ReturnsTheResource(
        int databaseLevel,
        int efLevel,
        bool group,
        bool existingTransaction
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var resource = await CreateBoundCompactAsync(rig, group);
        await using var transaction = await BeginHostTransactionAsync(rig, existingTransaction);
        _ = await Record.ExceptionAsync(() => ReadBoundCompactAsync(rig, group, resource.Id, "/scim/v2"));

        // Act
        var read = await ReadBoundCompactAsync(rig, group, resource.Id, "/scim");

        // Assert
        Assert.Equal(resource, read);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_RestrictedReadPolicy_ReturnsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var user = await rig.Store.CreateUserAsync(
            EfScimStoreValues.RestrictedIdentity,
            EfScimStoreValues.Alice,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            (null, null, null, "Alice Example"),
            (user.UserName, user.ExternalId, user.Active, user.DisplayName));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_RestrictedReadPolicy_ReturnsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var group = await rig.Store.CreateGroupAsync(
            EfScimStoreValues.RestrictedIdentity,
            new ScimGroupCreate("IT", "g-18"),
            TestCancellationToken);

        // Assert
        Assert.Equal((null, "IT"), (group.ExternalId, group.DisplayName));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReadCompact_RestrictedReadPolicy_ReturnsWhatTheRestrictedCreationReturned(
        int databaseLevel,
        int efLevel,
        bool group
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = group
            ? await rig.Store.CreateGroupAsync(
                EfScimStoreValues.RestrictedIdentity,
                new ScimGroupCreate("IT", "g-18"),
                TestCancellationToken)
            : await rig.Store.CreateUserAsync(
                EfScimStoreValues.RestrictedIdentity,
                EfScimStoreValues.Alice,
                TestCancellationToken);

        rig.Db.ChangeTracker.Clear();

        // Act
        var read = group
            ? await rig.Store.GetGroupAsync(EfScimStoreValues.RestrictedIdentity, created.Id, TestCancellationToken)
            : await rig.Store.GetUserAsync(EfScimStoreValues.RestrictedIdentity, created.Id, TestCancellationToken);

        // Assert
        Assert.Equal(created, read);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_UnrestrictedReadPolicyAfterARestrictedCreation_ReturnsEveryField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var user = await rig.Store.CreateUserAsync(
            EfScimStoreValues.RestrictedIdentity,
            EfScimStoreValues.Alice,
            TestCancellationToken);

        rig.Db.ChangeTracker.Clear();

        // Act
        var unrestricted = await rig.Store.GetUserAsync(EfScimStoreValues.Scope, user.Id, TestCancellationToken);

        // Assert
        Assert.NotNull(unrestricted);
        Assert.Equal(
            ("Alice", "ehr-17", (bool?)false),
            (unrestricted.UserName, unrestricted.ExternalId, unrestricted.Active));
    }

    private static Task<ScimResourceSnapshot> CreateTeamAsync(
        HostRig rig
    ) => rig.Store.CreateAsync(
        EfScimStoreValues.TeamsScope,
        EfScimStoreValues.Teams,
        ScimResourceInputValidator.Parse(EfScimStoreValues.TeamBody, EfScimStoreValues.Teams),
        TestCancellationToken);

    /// <summary>Reads, creates, deletes or replaces the team through the renamed collection.</summary>
    private static Task SendThroughRenamedAsync(
        HostRig rig,
        string operation,
        string id
    ) => operation switch
    {
        "POST" => rig.Store.CreateAsync(
            EfScimStoreValues.RenamedScope,
            EfScimStoreValues.Renamed,
            ScimResourceInputValidator.Parse(EfScimStoreValues.TeamBody, EfScimStoreValues.Renamed),
            TestCancellationToken),
        "DELETE" => rig.Store.DeleteAsync(
            EfScimStoreValues.RenamedScope,
            EfScimStoreValues.Renamed,
            id,
            null,
            TestCancellationToken),
        "PUT" => rig.Store.ReplaceAsync(
            EfScimStoreValues.RenamedScope,
            EfScimStoreValues.Renamed,
            id,
            ScimResourceInputValidator.Parse(EfScimStoreValues.TeamBody, EfScimStoreValues.Renamed),
            null,
            TestCancellationToken),
        _ => rig.Store.GetAsync(EfScimStoreValues.RenamedScope, EfScimStoreValues.Renamed, id, TestCancellationToken),
    };

    private static async Task<ScimStoredResource> CreateBoundCompactAsync(
        HostRig rig,
        bool group
    )
    {
        var configured = EfScimStoreValues.Scope.WithServiceBase(new Uri("https://scim.example/scim"));

        return group
            ? await rig.Store.CreateGroupAsync(configured, new ScimGroupCreate("IT"), TestCancellationToken)
            : await rig.Store.CreateUserAsync(configured, new ScimUserCreate("Alice"), TestCancellationToken);
    }

    /// <summary>Reads the compact resource under the service base with the given path.</summary>
    private static Task<ScimStoredResource?> ReadBoundCompactAsync(
        HostRig rig,
        bool group,
        string id,
        string path
    )
    {
        var scope = EfScimStoreValues.Scope.WithServiceBase(new Uri("https://scim.example" + path));

        return group
            ? rig.Store.GetGroupAsync(scope, id, TestCancellationToken)
            : rig.Store.GetUserAsync(scope, id, TestCancellationToken);
    }
}
