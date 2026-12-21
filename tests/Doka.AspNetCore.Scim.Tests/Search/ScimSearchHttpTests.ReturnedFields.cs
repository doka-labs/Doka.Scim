namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on which extension fields single reads and filtered searches read from the store.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("scope-restricted", false)]
    [InlineData("department-restricted", true)]
    public async Task Get_ExtensionFieldDeniedToTheCaller_OmitsItWithoutReadingItFromTheStore(
        string actor,
        bool schemaVisible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = new ScimMaterializationCounter();
        await using var host = await StartReturnedFieldHostAsync(fields, cancellationToken);
        var path = await host.CreateLargeDepartmentAsync(cancellationToken);
        var before = fields.Departments;

        // Act
        var reply = await host.ReplyAsync(path, actor, cancellationToken);

        // Assert
        var schema = ScimIdentitySchemas.EnterpriseUser.Id;
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.False(reply.Body.ContainsKey(schema));
        Assert.Equal(
            schemaVisible,
            (reply
                    .Body["schemas"]
                    ?.AsArray()
                ?? []).Any(item => (string?)item == schema));

        Assert.Equal(before, fields.Departments);
    }

    [Fact]
    public async Task Get_ExtensionFieldReadableByTheCaller_ReadsItOnceFromTheStore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = new ScimMaterializationCounter();
        await using var host = await StartReturnedFieldHostAsync(fields, cancellationToken);
        var path = await host.CreateLargeDepartmentAsync(cancellationToken);
        var before = fields.Departments;

        // Act
        var reply = await host.ReplyAsync(path, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var department = (string?)reply
            .Body[ScimIdentitySchemas.EnterpriseUser.Id]?["department"];

        Assert.Equal(64 * 1024, department?.Length);
        Assert.Equal(before + 1, fields.Departments);
    }

    [Fact]
    public async Task Search_FinanceFilterSelectingTheUserName_ReturnsOnlyTheUserName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = new ScimMaterializationCounter();
        await using var host = await StartReturnedFieldHostAsync(fields, cancellationToken);
        await host.CreateFinanceUserAsync(cancellationToken);

        // Act
        var page = await host.SearchFinanceAsync("userName", cancellationToken);

        // Assert
        var row = Assert.IsType<JsonNode>(
            Assert.Single(
                Assert
                    .IsType<JsonNode>(page["Resources"], exactMatch: false)
                    .AsArray()),
            exactMatch: false);

        var schema = ScimIdentitySchemas.EnterpriseUser.Id;
        Assert.Equal("filtered", (string?)row["userName"]);
        Assert.Contains(
            schema,
            Assert
                .IsType<JsonNode>(row["schemas"], exactMatch: false)
                .AsArray()
                .Select(value => (string?)value)
                .ToArray());

        Assert.False(
            row
                .AsObject()
                .ContainsKey(schema));
    }

    [Fact]
    public async Task Search_FinanceFilterSelectingTheUserName_MaterializesNoExtensionRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = new ScimMaterializationCounter();
        await using var host = await StartReturnedFieldHostAsync(fields, cancellationToken);
        await host.CreateFinanceUserAsync(cancellationToken);
        fields.Reset();

        // Act
        await host.SearchFinanceAsync("userName", cancellationToken);

        // Assert
        Assert.Equal(0, fields.Departments);
        Assert.Equal(0, fields.CostCenters);
    }

    [Fact]
    public async Task Search_FinanceFilterSelectingTheDepartment_ReturnsTheDepartment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = new ScimMaterializationCounter();
        await using var host = await StartReturnedFieldHostAsync(fields, cancellationToken);
        await host.CreateFinanceUserAsync(cancellationToken);
        var schema = ScimIdentitySchemas.EnterpriseUser.Id;

        // Act
        var page = await host.SearchFinanceAsync(schema + ":department", cancellationToken);

        // Assert
        var row = Assert.IsType<JsonNode>(
            Assert.Single(
                Assert
                    .IsType<JsonNode>(page["Resources"], exactMatch: false)
                    .AsArray()),
            exactMatch: false);

        Assert.Equal(new string('x', 64 * 1024), (string?)row[schema]?["department"]);
    }

    [Fact]
    public async Task Search_FinanceFilterSelectingTheDepartment_MaterializesOnlyTheDepartmentOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fields = new ScimMaterializationCounter();
        await using var host = await StartReturnedFieldHostAsync(fields, cancellationToken);
        await host.CreateFinanceUserAsync(cancellationToken);
        fields.Reset();

        // Act
        await host.SearchFinanceAsync(ScimIdentitySchemas.EnterpriseUser.Id + ":department", cancellationToken);

        // Assert
        Assert.Equal(1, fields.Departments);
        Assert.Equal(0, fields.CostCenters);
    }

    /// <summary>Starts a host whose store context counts the department values it reads.</summary>
    private static async Task<ScimSearchHttpTests> StartReturnedFieldHostAsync(
        ScimMaterializationCounter fields,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ConfigureServices = services
                    => services.ConfigureDbContext<HostContext>(options => options.AddInterceptors(fields)),
            },
            cancellationToken);

        return host;
    }

    /// <summary>Creates a user with a 64 KiB department and returns the read path that selects only it.</summary>
    private async Task<string> CreateLargeDepartmentAsync(
        CancellationToken cancellationToken
    )
    {
        var schema = ScimIdentitySchemas.EnterpriseUser.Id;
        using var created = await SendAsync(
            "Users",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, schema),
                ["userName"] = "private-fields",
                [schema] = new JsonObject { ["department"] = new string('x', 64 * 1024) },
            },
            HttpMethod.Post,
            cancellationToken);

        created.EnsureSuccessStatusCode();
        var id = (string?)(await BodyAsync(created, cancellationToken))["id"]
            ?? throw new InvalidOperationException("The user has no id.");

        return "Users/" + id + "?attributes=" + Uri.EscapeDataString(schema + ":department");
    }

    /// <summary>Creates a user in the finance cost center with a 64 KiB department.</summary>
    private async Task CreateFinanceUserAsync(
        CancellationToken cancellationToken
    )
    {
        var schema = ScimIdentitySchemas.EnterpriseUser.Id;
        using var created = await SendAsync(
            "Users",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, schema),
                ["userName"] = "filtered",
                [schema] = new JsonObject
                {
                    ["costCenter"] = "finance",
                    ["department"] = new string('x', 64 * 1024),
                },
            },
            HttpMethod.Post,
            cancellationToken);

        created.EnsureSuccessStatusCode();
    }

    /// <summary>Searches the finance cost center and returns only the selected attributes.</summary>
    private async Task<JsonObject> SearchFinanceAsync(
        string attributes,
        CancellationToken cancellationToken
    )
    {
        var schema = ScimIdentitySchemas.EnterpriseUser.Id;
        var query = "Users?filter="
            + Uri.EscapeDataString(schema + ":costCenter eq \"finance\"")
            + "&attributes="
            + Uri.EscapeDataString(attributes);

        using var response = await SendAsync(query, "all", null, HttpMethod.Get, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }
}
