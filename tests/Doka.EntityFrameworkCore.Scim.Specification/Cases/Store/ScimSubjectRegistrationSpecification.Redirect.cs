namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSubjectRegistrationSpecification<TServer>
{
    [Theory]
    [DatabaseLines("GET")]
    [DatabaseLines("HEAD")]
    [DatabaseLines("PUT")]
    [DatabaseLines("PATCH")]
    [DatabaseLines("DELETE")]
    public async Task CanRedirectAsync_ResourceOfTheRegisteringInventory_AllowsTheRedirect(
        int databaseLevel,
        int efLevel,
        string method
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        var owner = ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0];
        var id = await registrations.RegisterElsewhereAsync(owner, TestCancellationToken);

        // Act
        var allowed = await CanRedirectAsync(registrations, owner, id, method);

        // Assert
        Assert.True(allowed);
    }

    [Theory]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task CanRedirectAsync_ResourceOfAnotherSourceOrTenant_RefusesTheRedirect(
        int databaseLevel,
        int efLevel,
        int caller
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        var owners = ScimSubjectRegistrationValues.SubjectRegistrations.Owners;
        var id = await registrations.RegisterElsewhereAsync(owners[0], TestCancellationToken);

        // Act
        var allowed = await CanRedirectAsync(registrations, owners[caller], id, ScimHttpMethods.Get);

        // Assert
        Assert.False(allowed);
    }

    [Theory]
    [DatabaseLines]
    public async Task CanRedirectAsync_DeletedResource_RefusesTheRedirect(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        var owner = ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0];
        var id = await registrations.RegisterElsewhereAsync(owner, TestCancellationToken);
        await registrations
            .Services
            .GetRequiredService<IScimResourceService>()
            .DeleteAsync(owner, ScimIdentityResourceTypes.User, id, null, TestCancellationToken);

        // Act
        var allowed = await CanRedirectAsync(registrations, owner, id, ScimHttpMethods.Get);

        // Assert
        Assert.False(allowed);
    }

    private static async Task<bool> CanRedirectAsync(
        SubjectRegistrations registrations,
        ScimProvisioningScope caller,
        string id,
        string method
    )
    {
        await using var fresh = registrations.Services.CreateAsyncScope();

        var store = Assert.IsType<IScimSubjectRedirectStore>(
            fresh.ServiceProvider.GetRequiredService<IScimResourceService>(),
            exactMatch: false);

        return await store.CanRedirectAsync(caller, ScimIdentityResourceTypes.User, id, method, TestCancellationToken);
    }
}
