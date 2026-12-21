namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(false, false)]
    public async Task ReadCompact_TypedResourceInTheRegisteredCollection_ReturnsIt(
        int databaseLevel,
        int efLevel,
        bool user,
        bool compactFirst
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var collection = new CompactCollection(rig.Store, user, compactFirst);
        await collection.ArrangeCompactFirstAsync();
        var typed = await collection.CreateTypedAsync();

        // Act
        var read = await collection.ReadCompactAsync(IdOf(typed));

        // Assert
        Assert.NotNull(read);
        Assert.Equal("typed", collection.StoredNameOf(read));
    }

    [Theory]
    [DatabaseLines(true, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(false, false)]
    public async Task GetAsync_CompactResourceThroughTheRegisteredType_ReturnsIt(
        int databaseLevel,
        int efLevel,
        bool user,
        bool compactFirst
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var collection = new CompactCollection(rig.Store, user, compactFirst);
        var compact = await collection.ArrangeBothAsync();

        // Act
        var visible = await rig.Store.GetAsync(
            collection.CompactScope,
            collection.Type,
            compact,
            TestCancellationToken);

        // Assert
        Assert.NotNull(visible);
        Assert.Equal(
            "compact",
            visible
                .Resource
                .GetProperty(collection.NameField)
                .GetString());
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task GetUserAsync_CompactUserInTheRegisteredCollection_KeepsItsActiveFlag(
        int databaseLevel,
        int efLevel,
        bool compactFirst
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var collection = new CompactCollection(rig.Store, true, compactFirst);
        var compact = await collection.ArrangeBothAsync();

        // Act
        var read = await collection.ReadCompactAsync(compact);

        // Assert
        Assert.True(read?.Active);
    }

    [Theory]
    [DatabaseLines(true, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(false, false)]
    public async Task CreateAsync_CompactAndTypedResource_StoresBothInTheRegisteredCollection(
        int databaseLevel,
        int efLevel,
        bool user,
        bool compactFirst
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var collection = new CompactCollection(rig.Store, user, compactFirst);
        await collection.CreateFirstAsync();

        // Act
        await collection.CreateSecondAsync();

        // Assert
        Assert.Equal(
            2,
            await rig
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(row => row.ResourceEndpoint == collection.Type.Endpoint, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_CompactWithoutTheRequiredExtension_Returns400WithoutReservationOrJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => rig.Store.CreateUserAsync(
            EfScimStoreValues.RequiredExtensionScope,
            new ScimUserCreate("employee"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.False(
            await rig
                .Db
                .Set<ScimIdentityReservation>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_UserWithTheRequiredExtension_IsReadableCompactly(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var extension = ScimIdentitySchemas.EnterpriseUser;
        var body = new Dictionary<string, object>
        {
            ["schemas"] = new[] { EfScimStoreValues.RequiredExtensionType.BaseSchema.Id, extension.Id },
            ["userName"] = "employee",
            [extension.Id] = new { department = "Accounting" },
        };

        // Act
        var created = await rig.Store.CreateAsync(
            EfScimStoreValues.RequiredExtensionScope,
            EfScimStoreValues.RequiredExtensionType,
            ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(body),
                EfScimStoreValues.RequiredExtensionType),
            TestCancellationToken);

        // Assert
        var read = await rig.Store.GetUserAsync(
            EfScimStoreValues.RequiredExtensionScope,
            IdOf(created),
            TestCancellationToken);

        Assert.Equal("employee", read?.UserName);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_CompactWhenOnlyAnotherTypeMountsTheCollection_Returns503WithoutRows(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var employee = new ScimResourceTypeDefinition("Employee", "/%55sers", ScimIdentitySchemas.User);
        var scope = EfScimStoreValues.Scope.WithReferenceCatalog(new ScimResourceCatalog([employee]));

        // Act
        var error = await Record.ExceptionAsync(() => rig.Store.CreateUserAsync(
            scope,
            new ScimUserCreate("employee"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.False(
            await rig
                .Db
                .Set<ScimResourceRecord>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("compatible")]
    [DatabaseLines("incompatible")]
    public async Task GetGroupAsync_ExistingGroupUnderAnotherRegisteredCollection_Returns503(
        int databaseLevel,
        int efLevel,
        string registration
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var existing = await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("original"),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => rig.Store.GetGroupAsync(
            TeamsScope(registration),
            existing.Id,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("compatible")]
    [DatabaseLines("incompatible")]
    public async Task CreateGroupAsync_CompactUnderAnotherRegisteredCollection_Returns503AndKeepsTheExistingGroup(
        int databaseLevel,
        int efLevel,
        string registration
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.Store.CreateGroupAsync(
            EfScimStoreValues.Scope,
            new ScimGroupCreate("original"),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => rig.Store.CreateGroupAsync(
            TeamsScope(registration),
            new ScimGroupCreate("other"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(
            "/Groups",
            (await rig
                .Db
                .Set<ScimResourceRecord>()
                .SingleAsync(TestCancellationToken)).ResourceEndpoint);

        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>
    /// Registers the group type at /Teams, with the group schema or with the incompatible user schema.
    /// </summary>
    private static ScimProvisioningScope TeamsScope(
        string registration
    ) => EfScimStoreValues.Scope.WithReferenceCatalog(
        new ScimResourceCatalog(
        [
            new ScimResourceTypeDefinition(
                "Group",
                "/Teams",
                registration == "compatible"
                    ? ScimIdentitySchemas.Group
                    : ScimIdentitySchemas.User),
        ]));

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");

    /// <summary>
    /// A user or group collection registered at /Staff or /Teams; a compact resource is created through the
    /// compact operations and a typed one through the registered type, in the order the case chooses.
    /// </summary>
    private sealed class CompactCollection
    {
        private readonly bool _compactFirst;
        private readonly EfScimStore<HostContext> _store;
        private readonly bool _user;
        private string? _compact;

        internal CompactCollection(
            EfScimStore<HostContext> store,
            bool user,
            bool compactFirst
        )
        {
            _store = store;
            _user = user;
            _compactFirst = compactFirst;
            var standard = user
                ? ScimIdentityResourceTypes.User
                : ScimIdentityResourceTypes.Group;

            Type = new ScimResourceTypeDefinition(
                standard.Name,
                user
                    ? "/Staff"
                    : "/Teams",
                standard.BaseSchema,
                standard.Extensions);

            CompactScope = compactFirst
                ? EfScimStoreValues.Scope.WithReferenceCatalog(new ScimResourceCatalog([Type]))
                : new ScimProvisioningScope("tenant", "source", "actor", referenceTypes: [Type]);
        }

        internal ScimResourceTypeDefinition Type { get; }

        internal ScimProvisioningScope CompactScope { get; }

        internal string NameField => _user
            ? "userName"
            : "displayName";

        /// <summary>Creates the compact resource when the case creates it first.</summary>
        internal async Task ArrangeCompactFirstAsync()
        {
            if (_compactFirst)
            {
                _compact = (await CreateCompactAsync()).Id;
            }
        }

        /// <summary>Creates whichever resource the case creates first.</summary>
        internal async Task CreateFirstAsync()
        {
            if (_compactFirst)
            {
                _compact = (await CreateCompactAsync()).Id;
            }
            else
            {
                await CreateTypedAsync();
            }
        }

        /// <summary>Creates both resources in the order of the case and returns the id of the compact one.</summary>
        internal async Task<string> ArrangeBothAsync()
        {
            await CreateFirstAsync();
            await CreateSecondAsync();

            return _compact ?? throw new InvalidOperationException("The compact resource was not created.");
        }

        /// <summary>Creates whichever resource the case creates second.</summary>
        internal async Task CreateSecondAsync()
        {
            if (_compactFirst)
            {
                await CreateTypedAsync();
            }
            else
            {
                _compact = (await CreateCompactAsync()).Id;
            }
        }

        internal Task<ScimResourceSnapshot> CreateTypedAsync()
        {
            var payload = new Dictionary<string, object>
            {
                ["schemas"] = new[] { Type.BaseSchema.Id },
                [NameField] = "typed",
            };

            return _store.CreateAsync(
                CompactScope,
                Type,
                ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(payload), Type),
                TestCancellationToken);
        }

        internal Task<ScimStoredResource?> ReadCompactAsync(
            string id
        ) => _user
            ? _store.GetUserAsync(CompactScope, id, TestCancellationToken)
            : _store.GetGroupAsync(CompactScope, id, TestCancellationToken);

        internal string? StoredNameOf(
            ScimStoredResource resource
        ) => _user
            ? resource.UserName
            : resource.DisplayName;

        private Task<ScimStoredResource> CreateCompactAsync() => _user
            ? _store.CreateUserAsync(CompactScope, new ScimUserCreate("compact", Active: true), TestCancellationToken)
            : _store.CreateGroupAsync(CompactScope, new ScimGroupCreate("compact"), TestCancellationToken);
    }
}
