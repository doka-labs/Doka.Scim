namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Reads that own their transaction under a retrying execution strategy of the host.</summary>
public abstract partial class ScimAdapterSpecification<TServer>
{
    private static ScimProvisioningScope ServedGrant => ScimAdapterValues.ServedGrant;

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_TransientFailureUnderARetryingStrategy_ReadsAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = ResourceReadFailure();
        await using var host = await StartRetryingAsync(database, failure, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var identities = scope.ServiceProvider.GetRequiredService<IScimResourceStore>();
        failure.Armed = true;

        // Act
        var user = await identities.GetUserAsync(ServedGrant, id, cancellationToken);

        // Assert
        Assert.Equal(id, user?.Id);
        Assert.Equal(2, failure.Matches);
    }

    [Theory]
    [DatabaseLines]
    public async Task CanRedirectAsync_TransientFailureUnderARetryingStrategy_ReadsAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = ResourceReadFailure();
        await using var host = await StartRetryingAsync(database, failure, cancellationToken);
        var id = await CreateAliceAsync(host, cancellationToken);
        await using var scope = host.CreateScope();
        var redirects = (IScimSubjectRedirectStore)scope.ServiceProvider.GetRequiredService<IScimResourceService>();
        failure.Armed = true;

        // Act
        var allowed = await redirects.CanRedirectAsync(
            ServedGrant,
            ScimIdentityResourceTypes.User,
            id,
            "GET",
            cancellationToken);

        // Assert
        Assert.True(allowed);
        Assert.Equal(2, failure.Matches);
    }

    [Theory]
    [DatabaseLines]
    public async Task FindSubjectResourceIdAsync_TransientFailureUnderARetryingStrategy_ReadsAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = ResourceReadFailure();
        await using var host = await StartRetryingAsync(database, failure, cancellationToken);
        await using var scope = host.CreateScope();
        var subjects = scope.ServiceProvider.GetRequiredService<IScimSubjectCreationStore>();
        var created = await subjects.CreateForSubjectAsync(
            ServedGrant,
            "subject",
            ScimIdentityResourceTypes.User,
            ScimResourceInputValidator.Parse(
                """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}"""u8.ToArray(),
                ScimIdentityResourceTypes.User),
            cancellationToken);

        failure.Armed = true;

        // Act
        var found = await subjects.FindSubjectResourceIdAsync(
            ServedGrant,
            "subject",
            ScimIdentityResourceTypes.User,
            cancellationToken);

        // Assert
        Assert.Equal(
            created
                .Resource
                .GetProperty("id")
                .GetString(),
            found);

        Assert.Equal(2, failure.Matches);
    }

    private static Task<ScimAdapterHost> StartRetryingAsync(
        ScimTestDatabase database,
        ScimFirstCommandFailure failure,
        CancellationToken cancellationToken
    ) => ScimAdapterHost.StartAsync(
        database,
        ScimRetryingExecutionStrategyFactory.Register,
        builder => builder.AddInterceptors(failure),
        cancellationToken);

    private static ScimFirstCommandFailure ResourceReadFailure() => new(
        command => command
                .TrimStart()
                .StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
            && command.Contains("ScimResources", StringComparison.Ordinal),
        () => new ScimTransientFailure()) { Armed = false };
}
