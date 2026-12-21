using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on standalone search over a user collection mounted at a custom endpoint with manager references.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private static string ManagerDisplayPath => ScimIdentitySchemas.EnterpriseUser.Id + ":manager.displayName";

    [Fact]
    public async Task List_StandalonePeopleWithManagerDisplayAccess_ProjectsTheManagerDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var people = await StartStandalonePeopleAsync(cancellationToken);
        await using var host = people.Host;

        // Act
        using var list = await host.SendAsync(
            "People?attributes="
            + Uri.EscapeDataString(ManagerDisplayPath)
            + "&filter="
            + Uri.EscapeDataString("userName eq \"employee\""),
            "all",
            cancellationToken);

        // Assert
        await AssertManagerDisplayAsync(list, people.StaffId, cancellationToken);
    }

    [Theory]
    [InlineData("People/.search")]
    [InlineData(".search")]
    public async Task PostSearch_ManagerDisplayFilterOnPeopleOrTheRoot_FindsTheEmployeeWithTheManagerName(
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var people = await StartStandalonePeopleAsync(cancellationToken);
        await using var host = people.Host;
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray(SearchSchema),
            ["filter"] = ManagerDisplayPath + " eq \"Catalog Manager\"",
            ["attributes"] = new JsonArray(ManagerDisplayPath),
            ["startIndex"] = 1,
        };

        // Act
        using var filtered = await host.SendAsync(endpoint, "all", search, cancellationToken);

        // Assert
        await AssertManagerDisplayAsync(filtered, people.StaffId, cancellationToken);
    }

    [Fact]
    public async Task List_ManagerDisplayFilterWithoutDisplayAccess_FindsNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var people = await StartStandalonePeopleAsync(cancellationToken);
        await using var host = people.Host;
        host.App.Services.GetRequiredService<FixturePolicies>()
            .ManagerTargets = new ScimManagerDisplayTargets([]);

        var filter = ManagerDisplayPath + " eq \"Catalog Manager\"";

        // Act
        var reply = await host.ReplyAsync(
            "People?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            "all",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(0, (int?)reply.Body["totalResults"]);
    }

    private static async Task AssertManagerDisplayAsync(
        HttpResponseMessage response,
        string staffId,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await BodyAsync(response, cancellationToken);
        var row = Assert.Single(
            result["Resources"]
                ?.AsArray()
            ?? []);

        Assert.Equal(staffId, (string?)row?["id"]);
        Assert.Equal(
            "Catalog Manager",
            (string?)row?[ScimIdentitySchemas.EnterpriseUser.Id]?["manager"]?["displayName"]);
    }

    /// <summary>
    /// Starts a standalone search host whose users live at the People endpoint, stores a manager and an employee
    /// that references it, and grants the display of that manager.
    /// </summary>
    private static async Task<StandalonePeople> StartStandalonePeopleAsync(
        CancellationToken cancellationToken
    )
    {
        var user = new ScimResourceTypeDefinition(
            "User",
            "/People",
            ScimIdentitySchemas.User,
            [new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false)]);

        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes = [user],
                StandaloneSearch = true,
            },
            cancellationToken);

        var policies = host.App.Services.GetRequiredService<FixturePolicies>();
        var extension = ScimIdentitySchemas.EnterpriseUser.Id;
        await using var lifetime = host.App.Services.CreateAsyncScope();
        var store = lifetime.ServiceProvider.GetRequiredService<IScimResourceService>();
        var scope = new ScimProvisioningScope("tenant", "source", "import", serviceBase: policies.ServiceBase)
            .WithReferenceCatalog(new ScimResourceCatalog([user]));

        var boss = await InsertAsync(
            store,
            scope,
            user,
            new JsonObject
            {
                ["schemas"] = new JsonArray(user.BaseSchema.Id),
                ["userName"] = "boss",
                ["displayName"] = "Catalog Manager",
            },
            cancellationToken);

        var staff = await InsertAsync(
            store,
            scope,
            user,
            new JsonObject
            {
                ["schemas"] = new JsonArray(user.BaseSchema.Id, extension),
                ["userName"] = "employee",
                [extension] = new JsonObject
                {
                    ["manager"] = new JsonObject
                    {
                        ["$ref"] = policies.ServiceBase.AbsoluteUri.TrimEnd('/') + "/People/" + boss,
                    },
                },
            },
            cancellationToken);

        policies.ManagerTargets = new ScimManagerDisplayTargets([boss]);

        return new StandalonePeople(host, staff);
    }

    private static async Task<string> InsertAsync(
        IScimResourceService store,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition user,
        JsonObject body,
        CancellationToken cancellationToken
    )
    {
        var input = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), user);
        var result = await store.CreateAsync(scope, user, input, cancellationToken);

        return result
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The resource has no id.");
    }

    /// <summary>The standalone search host and the id of the employee with a manager.</summary>
    private sealed record StandalonePeople(
        ScimSearchHttpTests Host,
        string StaffId
    );
}
