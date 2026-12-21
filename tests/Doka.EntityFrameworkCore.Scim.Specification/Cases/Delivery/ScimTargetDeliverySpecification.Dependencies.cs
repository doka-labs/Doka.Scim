namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    // WHY: Dispatching the dependent, then its prerequisite, then the dependent again is one sequence; the contract
    // is that the dependent waits until the recipient holds the authoritative revision of its prerequisite.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CrossResourcePrerequisite_WaitsForAuthoritativeRecipientRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var creator = CreateProfile();
        var alice = await sandbox
            .Store(db, creator)
            .CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);

        var dependent = new ScimDeliveryProfile(
            "tenant",
            "idp",
            "app",
            "groups",
            1,
            ScimIdentityResourceTypes.Group,
            [new ScimFilterPath(null, "displayName", null)],
            (_, _) => [new ScimTargetDependency("profile", "User", alice.Id)]);

        await sandbox
            .Store(db, dependent)
            .CreateGroupAsync(Scope, new ScimGroupCreate("engineering"), TestCancellationToken);

        var receiver = new Receiver();

        // Act
        var waiting = await sandbox
            .Dispatch(db, dependent, receiver)
            .DispatchAsync(TestCancellationToken);

        var prerequisite = await sandbox
            .Dispatch(db, creator, receiver)
            .DispatchAsync(TestCancellationToken);

        var released = await sandbox
            .Dispatch(db, dependent, receiver)
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, waiting);
        Assert.Equal(ScimDeliveryProgress.Confirmed, prerequisite);
        Assert.Equal(ScimDeliveryProgress.Confirmed, released);
        Assert.Equal(
            ["User", "Group"],
            receiver
                .Calls
                .Select(call => call.ResourceType)
                .ToArray());
    }

    // WHY: Dispatching the group, then its released member, then the group again is one sequence; the contract is
    // that registered recipient mappings order the members first without an explicit dependency callback.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ReleasedGroupMembers_WaitForRegisteredRecipientMappings(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        using var sandbox = new Sandbox(database);
        await using var db = sandbox.Open();
        var user = CreateProfile();
        var group = new ScimDeliveryProfile(
            "tenant",
            "idp",
            "app",
            "groups",
            1,
            ScimIdentityResourceTypes.Group,
            [new ScimFilterPath(null, "members", "value")]);

        var store = new EfScimStore<TestDb>(
            db,
            new ScimUserNamePreparation(),
            sandbox.Clock,
            [],
            [
                new ScimDeliveryMapping<TestDb>(user, [user, group]),
                new ScimDeliveryMapping<TestDb>(group, [user, group]),
            ]);

        var alice = await store.CreateUserAsync(Scope, new ScimUserCreate("alice"), TestCancellationToken);
        var body = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { group.Type.BaseSchema.Id },
                    displayName = "engineering",
                    members = new[] { new { value = alice.Id } },
                }),
            group.Type);

        await store.CreateAsync(Scope, group.Type, body, TestCancellationToken);
        var receiver = new Receiver();

        // Act
        var waiting = await sandbox
            .Dispatch(db, group, receiver)
            .DispatchAsync(TestCancellationToken);

        var member = await sandbox
            .Dispatch(db, user, receiver)
            .DispatchAsync(TestCancellationToken);

        var released = await sandbox
            .Dispatch(db, group, receiver)
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, waiting);
        Assert.Equal(ScimDeliveryProgress.Confirmed, member);
        Assert.Equal(ScimDeliveryProgress.Confirmed, released);
        Assert.Equal(
            ["User", "Group"],
            receiver
                .Calls
                .Select(operation => operation.ResourceType)
                .ToArray());
    }
}
