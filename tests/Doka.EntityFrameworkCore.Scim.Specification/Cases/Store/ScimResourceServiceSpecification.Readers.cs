namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimResourceServiceSpecification<TServer>
{
    [Theory]
    [DatabaseLines("User")]
    [DatabaseLines("Employee")]
    public async Task GetAsync_UserOfTheBuiltInTypeOrAnAlias_ReturnsIt(
        int databaseLevel,
        int efLevel,
        string typeName
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var type = ScimResourceServiceValues.UserTypes[typeName];
        var id = await CreateUserOfAsync(lab, type);

        // Act
        var found = await lab.Store.GetAsync(ScimResourceServiceValues.Shared.Scope, type, id, TestCancellationToken);

        // Assert
        Assert.NotNull(found);
    }

    [Theory]
    [DatabaseLines("Group")]
    [DatabaseLines("Site")]
    public async Task GetAsync_GroupOfTheBuiltInTypeOrAnAlias_ReturnsIt(
        int databaseLevel,
        int efLevel,
        string typeName
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var type = ScimResourceServiceValues.GroupTypes[typeName];
        var id = await CreateGroupOfAsync(lab, type);

        // Act
        var found = await lab.Store.GetAsync(ScimResourceServiceValues.Shared.Scope, type, id, TestCancellationToken);

        // Assert
        Assert.NotNull(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_BuiltInUser_ReturnsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateUserOfAsync(lab, ScimIdentityResourceTypes.User);

        // Act
        var user = await lab.Store.GetUserAsync(ScimResourceServiceValues.Shared.Scope, id, TestCancellationToken);

        // Assert
        Assert.Equal(id, user?.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_UserCreatedThroughAnAliasType_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateUserOfAsync(lab, ScimResourceServiceValues.Employee);

        // Act
        var user = await lab.Store.GetUserAsync(ScimResourceServiceValues.Shared.Scope, id, TestCancellationToken);

        // Assert
        Assert.Null(user);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroupAsync_BuiltInGroup_ReturnsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateGroupOfAsync(lab, ScimIdentityResourceTypes.Group);

        // Act
        var group = await lab.Store.GetGroupAsync(ScimResourceServiceValues.Shared.Scope, id, TestCancellationToken);

        // Assert
        Assert.Equal(id, group?.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetGroupAsync_GroupCreatedThroughAnAliasType_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateGroupOfAsync(lab, ScimResourceServiceValues.Site);

        // Act
        var group = await lab.Store.GetGroupAsync(ScimResourceServiceValues.Shared.Scope, id, TestCancellationToken);

        // Assert
        Assert.Null(group);
    }

    [Theory]
    [DatabaseLines("User")]
    [DatabaseLines("Employee")]
    public async Task GetUserAsync_PendingEntraConnection_Returns503(
        int databaseLevel,
        int efLevel,
        string typeName
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateUserOfAsync(lab, ScimResourceServiceValues.UserTypes[typeName]);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.GetUserAsync(
            ScimResourceServiceValues.PendingEntra,
            id,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("Group")]
    [DatabaseLines("Site")]
    public async Task GetGroupAsync_PendingEntraConnection_Returns503(
        int databaseLevel,
        int efLevel,
        string typeName
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateGroupOfAsync(lab, ScimResourceServiceValues.GroupTypes[typeName]);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.GetGroupAsync(
            ScimResourceServiceValues.PendingEntra,
            id,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("Host_ScimResources", "Host_ScimIdentityReservations", "ReservationKey")]
    [DatabaseLines("Host_ScimUsers", "Host_ScimResources", "StorageKey")]
    [DatabaseLines("Host_ScimGroups", "Host_ScimResources", "StorageKey")]
    [DatabaseLines("Host_ScimJournalEntries", "Host_ScimIdentityReservations", "ReservationKey")]
    public async Task ListForeignKeysAsync_ResourceTable_ReferencesTheDurableStorageKeyOfItsParentOnce(
        int databaseLevel,
        int efLevel,
        string table,
        string parent,
        string target
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, builder => builder.UseScimStore("Host_"));

        // Act
        var keys = await lab.Database.ListForeignKeysAsync(table, TestCancellationToken);

        // Assert
        Assert.Equal(
            1,
            keys.Count(key => key.Column == "StorageKey"
                && key.ReferencedTable == parent
                && key.ReferencedColumn == target));
    }

    private static async Task<string> CreateUserOfAsync(
        ServiceLab lab,
        ScimResourceTypeDefinition type
    )
    {
        var input = new Dictionary<string, object>
        {
            ["schemas"] = new[] { type.BaseSchema.Id },
            ["userName"] = type.Name,
        };

        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            type,
            ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(input), type),
            TestCancellationToken);

        return Id(created);
    }

    private static async Task<string> CreateGroupOfAsync(
        ServiceLab lab,
        ScimResourceTypeDefinition type
    )
    {
        var input = new Dictionary<string, object>
        {
            ["schemas"] = new[] { type.BaseSchema.Id },
            ["displayName"] = type.Name,
        };

        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            type,
            ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(input), type),
            TestCancellationToken);

        return Id(created);
    }
}
