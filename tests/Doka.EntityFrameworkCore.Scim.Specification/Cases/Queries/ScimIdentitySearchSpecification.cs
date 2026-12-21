namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimIdentitySearchSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimIdentitySearchSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_CompletedCollectionSearch_RecordsItsDurationWithOnlyTheCollectionScope(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var measured = await MeasuredSearch.StartAsync(Server, databaseLevel, efLevel, cancellationToken);

        // Act
        var page = await measured.SearchAsync(measured.Request, cancellationToken);

        // Assert
        Assert.Empty(page.Resources);
        var capture = Assert.Single(measured.Captures);
        Assert.True(capture.Duration >= 0);
        var tag = Assert.Single(capture.Tags);
        Assert.Equal(("scim.search.scope", "collection"), (tag.Key, tag.Value));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_DeniedRootSearch_Throws403AndRecordsItsDurationWithOnlyTheRootScope(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var measured = await MeasuredSearch.StartAsync(Server, databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => measured.SearchAsync(
            [measured.Request with { CanReadField = (_, _) => false }],
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var capture = Assert.Single(measured.Captures);
        Assert.True(capture.Duration >= 0);
        var tag = Assert.Single(capture.Tags);
        Assert.Equal(("scim.search.scope", "root"), (tag.Key, tag.Value));
    }

    [Theory]
    [DatabaseLines("filter")]
    [DatabaseLines("sort")]
    [DatabaseLines("count")]
    [DatabaseLines("schema-filter")]
    [DatabaseLines("missing-identity")]
    public async Task SearchAsync_QueryOnAFieldOrIdentityTheInventoryCannotRead_Throws403(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var direct = await DirectSearch.StartAsync(Server, databaseLevel, efLevel, cancellationToken);
        var request = direct.Request(operation);

        // Act
        var error = await Record.ExceptionAsync(() => direct.Search.SearchAsync(request, cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_ReadPolicyIntersectedWithAFieldVariant_ReturnsOnlyFieldsBothAllow(
        int databaseLevel,
        int efLevel,
        bool root
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var direct = await DirectSearch.StartAsync(Server, databaseLevel, efLevel, cancellationToken);
        var request = direct.Request(
            root
                ? "root"
                : "rows");

        // Act
        var result = root
            ? await direct.Search.SearchAsync([request], cancellationToken)
            : await direct.Search.SearchAsync(request, cancellationToken);

        // Assert
        Assert.Equal(1, result.TotalResults);
        var row = Assert.Single(result.Resources);
        Assert.Equal("public-login", row.UserName);
        Assert.Null(row.DisplayName);
        Assert.NotNull(result.Snapshots);
        var resource = Assert.Single(result.Snapshots)
            .Resource;

        Assert.False(resource.TryGetProperty("displayName", out _));
        Assert.False(resource.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out _));
        Assert.DoesNotContain(
            ScimIdentitySchemas.EnterpriseUser.Id,
            resource
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task SearchAsync_SortThroughAProtectedOrderingInput_Throws403WithoutAnyQuery(
        int databaseLevel,
        int efLevel,
        bool protectedParent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var connection = database.CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        var observer = new ScimQueryObserver();
        var options = HostBuilder<ScimSearchContext>(database, connection)
            .UseScimStore("Sort_")
            .AddInterceptors(observer)
            .Options;

        await using var db = new ScimSearchContext(options);
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var extension = LabelsExtension(protectedParent);
        var user = ScimIdentityResourceTypes.User;
        var type = new ScimResourceTypeDefinition(
            user.Name,
            user.Endpoint,
            user.BaseSchema,
            [new ScimSchemaExtension(extension, false)]);

        var search = new EfScimIdentitySearch<ScimSearchContext>(db, new ScimUserNamePreparation());
        var query = new ScimIdentitySearchRequest(
            new ScimProvisioningScope("tenant", "source", "admin"),
            type,
            null,
            extension.Id + ":labels.label",
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true);

        observer.Reads.Clear();

        // Act
        var error = await Record.ExceptionAsync(() => search.SearchAsync(query, cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Empty(observer.Reads);
    }

    private static DbContextOptionsBuilder<TContext> HostBuilder<TContext>(
        ScimTestDatabase database,
        DbConnection connection
    )
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.UseHost(builder, connection);

        return builder;
    }

    /// <summary>
    /// Labels whose parent is never returned, or whose primary flag needs protected storage; either way the labels
    /// cannot be ordered without disclosing a protected input.
    /// </summary>
    private static ScimSchemaDefinition LabelsExtension(
        bool protectedParent
    ) => new(
        "urn:example:2.0:Labels",
        "Labels",
        [
            new ScimAttributeDefinition(
                "labels",
                ScimAttributeType.Complex,
                multiValued: true,
                returned: protectedParent
                    ? ScimReturned.Never
                    : ScimReturned.Default,
                subAttributes:
                [
                    new ScimAttributeDefinition("label", ScimAttributeType.Text),
                    new ScimAttributeDefinition(
                        "primary",
                        ScimAttributeType.Boolean,
                        requiresProtectedStorage: !protectedParent),
                ]),
        ]);
}
