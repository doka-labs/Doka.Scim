namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSubjectRegistrationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task FindSubjectResourceIdAsync_RegisteringInventory_FindsTheSubject(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(5, TestCancellationToken);

        // Act
        var found = await registrations.FindAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0],
            "subject-0",
            TestCancellationToken);

        // Assert
        Assert.NotNull(found);
    }

    [Theory]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task FindSubjectResourceIdAsync_OtherSourceOrTenant_FindsNothing(
        int databaseLevel,
        int efLevel,
        int owner
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(5, TestCancellationToken);

        // Act
        var found = await registrations.FindAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[owner],
            "subject-0",
            TestCancellationToken);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateForSubjectAsync_SameSubjectInAnotherSource_RegistersADistinctFindableResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(5, TestCancellationToken);
        var first = await registrations.FindAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0],
            "subject-0",
            TestCancellationToken);

        var owner = ScimSubjectRegistrationValues.SubjectRegistrations.Owners[1];

        // Act
        var id = await registrations.RegisterElsewhereAsync(owner, TestCancellationToken);

        // Assert
        Assert.NotEqual(first, id);
        Assert.Equal(id, await registrations.FindAsync(owner, "subject-0", TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateForSubjectAsync_SameSubjectInAnotherTenantsThirdInventory_RegistersADistinctResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(5, TestCancellationToken);
        var first = await registrations.FindAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0],
            "subject-0",
            TestCancellationToken);

        var otherSource = await registrations.RegisterElsewhereAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[1],
            TestCancellationToken);

        var owner = ScimSubjectRegistrationValues.SubjectRegistrations.Owners[2];

        // Act
        var id = await registrations.RegisterElsewhereAsync(owner, TestCancellationToken);

        // Assert
        Assert.DoesNotContain(id, new[] { first, otherSource });
        Assert.Equal(id, await registrations.FindAsync(owner, "subject-0", TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task FindSubjectResourceIdAsync_AfterRegistrationsInOtherInventories_StillFindsTheFirstResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(5, TestCancellationToken);
        var first = await registrations.FindAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0],
            "subject-0",
            TestCancellationToken);

        await registrations.RegisterElsewhereAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[1],
            TestCancellationToken);

        await registrations.RegisterElsewhereAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[2],
            TestCancellationToken);

        // Act
        var found = await registrations.FindAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0],
            "subject-0",
            TestCancellationToken);

        // Assert
        Assert.Equal(first, found);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateForSubjectAsync_UserNameOfAnotherSubject_Throws409UniquenessAndRegistersNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var registrations = await SubjectRegistrations.StartAsync(Server, databaseLevel, efLevel);
        await registrations.ArrangeWavesAsync(5, TestCancellationToken);
        var collision = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject-0-first"}"""u8.ToArray(),
            ScimIdentityResourceTypes.User);

        // Act
        var error = await Record.ExceptionAsync(() => registrations.Lookup.CreateForSubjectAsync(
            ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0],
            "unregistered",
            ScimIdentityResourceTypes.User,
            collision,
            TestCancellationToken));

        // Assert
        var duplicateName = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, duplicateName.Status);
        Assert.Equal("uniqueness", duplicateName.ScimType);
        Assert.Null(
            await registrations.FindAsync(
                ScimSubjectRegistrationValues.SubjectRegistrations.Owners[0],
                "unregistered",
                TestCancellationToken));
    }
}
