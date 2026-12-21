using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimLiveCursorSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task Search_FinanceFilterSelectingTheUserName_ReturnsOnlyTheUserName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await CursorHost.StartAsync(database, "returned-fields", cancellationToken);
        await CreateFinanceUserAsync(host);

        // Act
        var page = await SearchFinanceAsync(host, "userName");

        // Assert
        var row = Assert.Single(
            page
                .Body
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "filtered",
            row
                .GetProperty("userName")
                .GetString());

        Assert.Contains(
            ScimIdentitySchemas.EnterpriseUser.Id,
            row
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(value => value.GetString())
                .ToArray());

        Assert.False(row.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task Search_FinanceFilterSelectingTheUserName_MaterializesNoExtensionRow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await CursorHost.StartAsync(database, "returned-fields", cancellationToken);
        await CreateFinanceUserAsync(host);
        host.Fields.Reset();

        // Act
        await SearchFinanceAsync(host, "userName");

        // Assert
        Assert.Equal(0, host.Fields.Departments);
        Assert.Equal(0, host.Fields.CostCenters);
    }

    [Theory]
    [DatabaseLines]
    public async Task Search_FinanceFilterSelectingTheDepartment_ReturnsTheDepartment(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await CursorHost.StartAsync(database, "returned-fields", cancellationToken);
        await CreateFinanceUserAsync(host);

        // Act
        var page = await SearchFinanceAsync(host, ScimIdentitySchemas.EnterpriseUser.Id + ":department");

        // Assert
        var row = Assert.Single(
            page
                .Body
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            new string('x', 64 * 1024),
            row
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("department")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task Search_FinanceFilterSelectingTheDepartment_MaterializesOnlyTheDepartmentOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await CursorHost.StartAsync(database, "returned-fields", cancellationToken);
        await CreateFinanceUserAsync(host);
        host.Fields.Reset();

        // Act
        await SearchFinanceAsync(host, ScimIdentitySchemas.EnterpriseUser.Id + ":department");

        // Assert
        Assert.Equal(1, host.Fields.Departments);
        Assert.Equal(0, host.Fields.CostCenters);
    }

    /// <summary>Creates a user in the finance cost center with a 64 KiB department.</summary>
    private static Task<JsonElement> CreateFinanceUserAsync(
        CursorHost host
    )
    {
        var schema = ScimIdentitySchemas.EnterpriseUser.Id;

        return host.RequireAsync(
            HttpMethod.Post,
            "Users",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, schema),
                ["userName"] = "filtered",
                [schema] = new JsonObject
                {
                    ["costCenter"] = "finance",
                    ["department"] = new string('x', 64 * 1024),
                },
            });
    }

    private static Task<Reply> SearchFinanceAsync(
        CursorHost host,
        string attributes
    ) => host.CallAsync(
        HttpMethod.Get,
        "Users?filter="
        + Uri.EscapeDataString(ScimIdentitySchemas.EnterpriseUser.Id + ":costCenter eq \"finance\"")
        + "&attributes="
        + Uri.EscapeDataString(attributes));
}
