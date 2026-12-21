namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true, "inactive-connection")]
    [DatabaseLines(true, "other-service-base")]
    [DatabaseLines(true, "other-endpoint")]
    [DatabaseLines(false, "inactive-connection")]
    [DatabaseLines(false, "other-service-base")]
    [DatabaseLines(false, "other-endpoint")]
    public async Task FindSubjectResourceIdAsync_ScopeOrEndpointOtherThanTheRegistration_Returns503(
        int databaseLevel,
        int efLevel,
        bool hostTransaction,
        string mismatch
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await CreateRegisteredSubjectAsync(rig);
        await using var transaction = await BeginHostTransactionAsync(rig, hostTransaction);
        var user = ScimIdentityResourceTypes.User;
        var (scope, type) = mismatch switch
        {
            "inactive-connection" => (EfScimStoreValues.SubjectScope.WithEntraConnection("inactive"), user),
            "other-service-base" => (
                EfScimStoreValues.SubjectScope.WithServiceBase(new Uri("https://other.example/scim")), user),
            _ => (EfScimStoreValues.SubjectScope,
                new ScimResourceTypeDefinition(user.Name, "/OtherUsers", user.BaseSchema)),
        };

        // Act
        var error = await Record.ExceptionAsync(() => rig.Store.FindSubjectResourceIdAsync(
            scope,
            "registered",
            type,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task FindSubjectResourceIdAsync_TypeWithAnotherSchemaAtTheRegisteredEndpoint_ReturnsNull(
        int databaseLevel,
        int efLevel,
        bool hostTransaction
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await CreateRegisteredSubjectAsync(rig);
        await using var transaction = await BeginHostTransactionAsync(rig, hostTransaction);
        var user = ScimIdentityResourceTypes.User;

        // Act
        var found = await rig.Store.FindSubjectResourceIdAsync(
            EfScimStoreValues.SubjectScope,
            "registered",
            new ScimResourceTypeDefinition(user.Name, user.Endpoint, ScimIdentitySchemas.Group),
            TestCancellationToken);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task FindSubjectResourceIdAsync_RegisteredSourceAndType_ReturnsTheResourceInTheCurrentTransaction(
        int databaseLevel,
        int efLevel,
        bool hostTransaction
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await CreateRegisteredSubjectAsync(rig);
        await using var transaction = await BeginHostTransactionAsync(rig, hostTransaction);

        // Act
        var found = await rig.Store.FindSubjectResourceIdAsync(
            EfScimStoreValues.SubjectScope,
            "registered",
            ScimIdentityResourceTypes.User,
            TestCancellationToken);

        // Assert
        Assert.Equal(IdOf(created), found);
        Assert.Same(transaction, rig.Db.Database.CurrentTransaction);
    }

    private static Task<ScimResourceSnapshot> CreateRegisteredSubjectAsync(
        HostRig rig
    ) => rig.Store.CreateForSubjectAsync(
        EfScimStoreValues.SubjectScope,
        "registered",
        ScimIdentityResourceTypes.User,
        ScimResourceInputValidator.Parse(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}"""u8.ToArray(),
            ScimIdentityResourceTypes.User),
        TestCancellationToken);

    /// <summary>Begins a host transaction when the case looks the subject up inside one.</summary>
    private static async Task<IDbContextTransaction?> BeginHostTransactionAsync(
        HostRig rig,
        bool hostTransaction
    ) => hostTransaction
        ? await rig.Db.Database.BeginTransactionAsync(TestCancellationToken)
        : null;
}
