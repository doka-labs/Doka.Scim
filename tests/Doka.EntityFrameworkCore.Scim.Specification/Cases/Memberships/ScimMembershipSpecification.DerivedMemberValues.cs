using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    private static ScimProvisioningScope MemberValueWriter => new(
        "tenant",
        "feed",
        "actor",
        (schema, path) => schema == ScimMembershipValues.Group.BaseSchema.Id
            && path is "displayName" or "members" or "members.value",
        new Uri("https://scim.example/scim/v2"));

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAndPatchAsync_WriterOfMemberValuesOnly_CompletesTypeAndReferenceWithoutADenial(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var scope = MemberValueWriter;
        var first = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "first" });
        var second = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "second" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("readers", first), scope);

        // Act
        await ReplaceGroupAsync(store, scope, group, Body("readers", first));
        await ReplaceGroupAsync(store, scope, group, Body("readers"));
        await ReplaceGroupAsync(store, scope, group, Body("readers", first));
        var patched = await store.PatchAsync(
            scope,
            ScimMembershipValues.Group,
            group,
            AddValueMember(second),
            null,
            TestCancellationToken);

        // Assert
        var stored = await store.GetAsync(scope, ScimMembershipValues.Group, group, TestCancellationToken);
        Assert.NotNull(stored);
        foreach (var snapshot in new[] { patched, stored })
        {
            Assert.Equal(
                new[]
                    {
                        first + " User https://scim.example/scim/v2/Users/" + first,
                        second + " User https://scim.example/scim/v2/Users/" + second,
                    }
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
                snapshot
                    .Resource
                    .GetProperty("members")
                    .EnumerateArray()
                    .Select(member => member
                            .GetProperty("value")
                            .GetString()
                        + " "
                        + member
                            .GetProperty("type")
                            .GetString()
                        + " "
                        + member
                            .GetProperty("$ref")
                            .GetString())
                    .Order(StringComparer.Ordinal)
                    .ToArray());
        }
    }

    [Theory]
    [DatabaseLines("type", "Group")]
    [DatabaseLines("$ref", "Users/")]
    public async Task
        ReplaceAsync_WriterOfMemberValuesOnlyAddsAMemberWithAnotherTypeOrReference_IsForbiddenWithoutAChange(
            int databaseLevel,
            int efLevel,
            string name,
            string sent
        )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Context(database, connection);
        var store = CreateStore(db);
        var scope = MemberValueWriter;
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        var added = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "added" });
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("readers", user), scope);
        var before = await store.GetAsync(scope, ScimMembershipValues.Group, group, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged group is missing.");

        var body = Body("readers", user, added);
        var members = Assert.IsType<JsonArray>(body["members"]);
        Assert
            .IsType<JsonObject>(members[1])[name] = name == "type"
            ? sent
            : sent + added;

        // Act
        var error = await Record.ExceptionAsync(() => ReplaceGroupAsync(store, scope, group, body));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((403, "Attribute write denied."), (failure.Status, failure.Message));
        await using var reader = Context(database, connection);
        var after = await CreateStore(reader)
            .GetAsync(scope, ScimMembershipValues.Group, group, TestCancellationToken);

        Assert.NotNull(after);
        Assert.Equal(before.Revision, after.Revision);
    }

    private static Task<ScimResourceSnapshot> ReplaceGroupAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
        string id,
        JsonObject body
    ) => store.ReplaceAsync(
        scope,
        ScimMembershipValues.Group,
        id,
        Bind(ScimMembershipValues.Group, body),
        null,
        TestCancellationToken);
}
