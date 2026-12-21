using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    private const string WorkEmailPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"emails[type eq \"work\"].value","value":"after@example.test"}]}
        """;

    [Theory]
    [DatabaseLines("displayName", """{"op":"replace","path":"displayName","value":"Visible"}""")]
    [DatabaseLines("name", """{"op":"replace","path":"name.givenName","value":"Alex"}""")]
    [DatabaseLines("name.givenName", """{"op":"add","value":{"name":{"givenName":"Alex"}}}""")]
    [DatabaseLines("emails.value", """{"op":"replace","path":"emails","value":[{"value":"a@example.test"}]}""")]
    public async Task PatchAsync_AssignmentWithoutWriteAccessOfTheEqualValue_AppliesTheOtherChanges(
        int databaseLevel,
        int efLevel,
        string deniedField,
        string assignment
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await CreateProfileUserAsync(rig);

        // Act
        var patched = await PatchWithoutWriteAccessAsync(rig, created, deniedField, assignment);

        // Assert
        Assert.Equal(created.Revision + 1, patched.Revision);
        Assert.Equal(
            "Visible",
            patched
                .Resource
                .GetProperty("displayName")
                .GetString());

        Assert.True(
            patched
                .Resource
                .GetProperty("active")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines("displayName", """{"op":"replace","path":"displayName","value":"Changed"}""")]
    [DatabaseLines("name", """{"op":"replace","path":"name.givenName","value":"Other"}""")]
    [DatabaseLines("name.givenName", """{"op":"add","value":{"name":{"givenName":"Other"}}}""")]
    [DatabaseLines("emails.value", """{"op":"replace","path":"emails","value":[{"value":"b@example.test"}]}""")]
    public async Task PatchAsync_AssignmentWithoutWriteAccessOfAnotherValue_Returns403(
        int databaseLevel,
        int efLevel,
        string deniedField,
        string assignment
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await CreateProfileUserAsync(rig);

        // Act
        var error = await Record.ExceptionAsync(() => PatchWithoutWriteAccessAsync(
            rig,
            created,
            deniedField,
            assignment));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("displayName", """{"op":"replace","path":"displayName","value":"Changed"}""")]
    [DatabaseLines("name", """{"op":"replace","path":"name.givenName","value":"Other"}""")]
    [DatabaseLines("name.givenName", """{"op":"add","value":{"name":{"givenName":"Other"}}}""")]
    [DatabaseLines("emails.value", """{"op":"replace","path":"emails","value":[{"value":"b@example.test"}]}""")]
    [DatabaseLines(
        "emails.value",
        """{"op":"replace","path":"emails[value eq \"absent@example.test\"].value","value":"a@example.test"}""")]
    public async Task PatchAsync_AssignmentWithoutWriteAccess_KeepsTheResourceItsRevisionAndTheJournal(
        int databaseLevel,
        int efLevel,
        string deniedField,
        string assignment
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await CreateProfileUserAsync(rig);

        // Act
        _ = await Record.ExceptionAsync(() => PatchWithoutWriteAccessAsync(rig, created, deniedField, assignment));

        // Assert
        rig.Db.ChangeTracker.Clear();
        var retained = await rig.Store.GetAsync(
            EfScimStoreValues.Scope,
            ScimIdentityResourceTypes.User,
            IdOf(created),
            TestCancellationToken);

        Assert.NotNull(retained);
        Assert.Equal(created.Revision, retained.Revision);
        Assert.True(JsonElement.DeepEquals(created.Resource, retained.Resource));
        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("emails")]
    [DatabaseLines("emails.type")]
    public async Task PatchAsync_SelectorFieldWithoutReadAccess_Returns403(
        int databaseLevel,
        int efLevel,
        string deniedField
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await CreateWorkEmailUserAsync(rig);

        // Act
        var error = await Record.ExceptionAsync(() => PatchWorkEmailAsync(
            rig,
            created,
            EfScimStoreValues.Scope.WithReadPolicy((_, field) => field != deniedField)));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("emails")]
    [DatabaseLines("emails.type")]
    public async Task PatchAsync_SelectorFieldWithoutReadAccess_KeepsTheValueItsRevisionAndTheJournal(
        int databaseLevel,
        int efLevel,
        string deniedField
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await CreateWorkEmailUserAsync(rig);

        // Act
        _ = await Record.ExceptionAsync(() => PatchWorkEmailAsync(
            rig,
            created,
            EfScimStoreValues.Scope.WithReadPolicy((_, field) => field != deniedField)));

        // Assert
        rig.Db.ChangeTracker.Clear();
        var retained = await rig.Store.GetAsync(
            EfScimStoreValues.Scope,
            ScimIdentityResourceTypes.User,
            IdOf(created),
            TestCancellationToken);

        Assert.NotNull(retained);
        Assert.Equal(created.Revision, retained.Revision);
        Assert.Equal("before@example.test", FirstEmail(retained));
        Assert.Equal(
            1,
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("emails")]
    [DatabaseLines("emails.type")]
    public async Task PatchAsync_FullAccessAfterARefusedSelector_UpdatesTheSelectedValue(
        int databaseLevel,
        int efLevel,
        string deniedField
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var created = await CreateWorkEmailUserAsync(rig);
        _ = await Record.ExceptionAsync(() => PatchWorkEmailAsync(
            rig,
            created,
            EfScimStoreValues.Scope.WithReadPolicy((_, field) => field != deniedField)));

        rig.Db.ChangeTracker.Clear();

        // Act
        var updated = await PatchWorkEmailAsync(rig, created, EfScimStoreValues.Scope);

        // Assert
        Assert.Equal("after@example.test", FirstEmail(updated));
    }

    private static Task<ScimResourceSnapshot> CreateProfileUserAsync(
        HostRig rig
    ) => rig.Store.CreateAsync(
        EfScimStoreValues.Scope,
        ScimIdentityResourceTypes.User,
        ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"test",
                 "displayName":"Visible","name":{"givenName":"Alex"},"emails":[{"value":"a@example.test"}]}
                """u8.ToArray(),
            ScimIdentityResourceTypes.User),
        TestCancellationToken);

    /// <summary>Activates the user together with the assignment, under a policy that cannot write the field.</summary>
    private static Task<ScimResourceSnapshot> PatchWithoutWriteAccessAsync(
        HostRig rig,
        ScimResourceSnapshot created,
        string deniedField,
        string assignment
    ) => rig.Store.PatchAsync(
        EfScimStoreValues.Scope.WithWritePolicy((_, field) => field != deniedField),
        ScimIdentityResourceTypes.User,
        IdOf(created),
        ScimPatchParser.Parse(
            Encoding.UTF8.GetBytes(
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                 {"op":"replace","path":"active","value":true},{{assignment}}]}
                """),
            ScimIdentityResourceTypes.User),
        null,
        TestCancellationToken);

    private static Task<ScimResourceSnapshot> CreateWorkEmailUserAsync(
        HostRig rig
    ) => rig.Store.CreateAsync(
        EfScimStoreValues.Scope,
        ScimIdentityResourceTypes.User,
        ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"test",
                 "emails":[{"type":"work","value":"before@example.test"}]}
                """u8.ToArray(),
            ScimIdentityResourceTypes.User),
        TestCancellationToken);

    private static Task<ScimResourceSnapshot> PatchWorkEmailAsync(
        HostRig rig,
        ScimResourceSnapshot created,
        ScimProvisioningScope scope
    ) => rig.Store.PatchAsync(
        scope,
        ScimIdentityResourceTypes.User,
        IdOf(created),
        ScimPatchParser.Parse(Encoding.UTF8.GetBytes(WorkEmailPatch), ScimIdentityResourceTypes.User),
        null,
        TestCancellationToken);

    private static string? FirstEmail(
        ScimResourceSnapshot snapshot
    ) => snapshot
        .Resource
        .GetProperty("emails")[0]
        .GetProperty("value")
        .GetString();
}
