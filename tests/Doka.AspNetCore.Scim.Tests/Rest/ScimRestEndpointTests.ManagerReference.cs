using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

/// <summary>
///     A record format that names the id of a manager without its <c>$ref</c>: the stored <c>$ref</c> follows a
///     changed id and survives every other change.
/// </summary>
public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("PUT", null, true)]
    [InlineData("PUT", "manager.$ref", true)]
    [InlineData("PUT", "manager", true)]
    [InlineData("PUT", null, false)]
    [InlineData("PUT", "manager.$ref", false)]
    [InlineData("PUT", "manager", false)]
    [InlineData("PATCH", null, true)]
    [InlineData("PATCH", "manager.$ref", true)]
    [InlineData("PATCH", "manager", true)]
    [InlineData("PATCH", null, false)]
    [InlineData("PATCH", "manager.$ref", false)]
    [InlineData("PATCH", "manager", false)]
    public async Task ChangeOfManagerId_StoredReferenceOutsideTheFormat_DropsTheReference(
        string method,
        string? unreadable,
        bool sets
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, BossChannel());
        var (path, _, second) = await CreateManagedUserAsync(host, cancellationToken);
        if (unreadable is not null)
        {
            policy.CanReadField = (_, field) => !IsAtOrBelow(field, unreadable);
        }

        var boss = sets
            ? "\"" + second + "\""
            : "null";

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-1",
            cancellationToken,
            $$"""{"login":"alice","boss":{{boss}} }""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        var manager = Manager(await host.ReadScimAsync(path, cancellationToken));
        Assert.Equal(
            sets
                ? $$"""{"value":"{{second}}"}"""
                : null,
            manager);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task RemovalOfManagerId_StoredReferenceOutsideTheFormat_LeavesWhatAScimRemovalLeaves(
        string method
    )
    {
        // Arrange
        const string enterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, null, BossChannel());
        var (path, first, _) = await CreateManagedUserAsync(host, cancellationToken);
        var twin = await host.CreateScimUserAsync(
            "dora",
            cancellationToken,
            $$"""
            ,"{{enterprise}}":{"manager":{"value":"{{first}}","$ref":"../Users/{{first}}"} }
            """);

        var (removed, expected) = await host.Scim.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + twin,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"remove","path":"{{enterprise}}:manager"}]}
            """);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-1",
            cancellationToken,
            """{"login":"alice","boss":null}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, removed);
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        var user = await host.ReadScimAsync(path, cancellationToken);
        Assert.Equal(
            expected
                .GetProperty("schemas")
                .GetRawText(),
            user
                .GetProperty("schemas")
                .GetRawText());

        Assert.Equal(
            expected.TryGetProperty(enterprise, out var left)
                ? left.GetRawText()
                : null,
            user.TryGetProperty(enterprise, out var stored)
                ? stored.GetRawText()
                : null);
    }

    [Theory]
    [InlineData("PATCH", true)]
    [InlineData("PATCH", false)]
    [InlineData("PUT", true)]
    public async Task ChangeOfRecord_ManagerIdUnchanged_KeepsTheStoredReference(
        string method,
        bool sendsId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, null, BossChannel());
        var (path, first, _) = await CreateManagedUserAsync(host, cancellationToken);
        var boss = sendsId
            ? ",\"boss\":\"" + first + "\""
            : string.Empty;

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-1",
            cancellationToken,
            $$"""{"login":"alicia"{{boss}} }""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        var user = await host.ReadScimAsync(path, cancellationToken);
        Assert.Equal("alicia", Text(user, "userName"));
        Assert.Contains("../Users/" + first, Manager(user), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PUT", 400)]
    [InlineData("PATCH", 403)]
    public async Task ChangeOfManagerId_ReferenceTheChannelMayNotWrite_IsRefusedWithoutEffect(
        string method,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, BossChannel());
        var (path, _, second) = await CreateManagedUserAsync(host, cancellationToken);
        var before = await host.ReadScimAsync(path, cancellationToken);
        policy.CanWriteField = (_, field) => field != "manager.$ref";

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-1",
            cancellationToken,
            $$"""{"login":"alice","boss":"{{second}}"}""");

        // Assert
        Assert.True((int)answer.Status == status, answer.Text);
        Assert.Equal(before.GetRawText(), (await host.ReadScimAsync(path, cancellationToken)).GetRawText());
    }

    private static ScimRestChannelOptions BossChannel() => new(
        "hr",
        new ScimRestResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [
                    new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                    new ScimImportField(
                        ["boss"],
                        new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "manager", "value")),
                ]),
            ["number"],
            new ScimFilterPath(null, "externalId", null)),
        null);

    /// <summary>Creates two managers and a User whose manager the first one is, by value and <c>$ref</c>.</summary>
    private static async Task<(string Path, string First, string Second)> CreateManagedUserAsync(
        ScimRestTestHost host,
        CancellationToken cancellationToken
    )
    {
        var first = await host.CreateScimUserAsync("bea", cancellationToken);
        var second = await host.CreateScimUserAsync("cara", cancellationToken);
        var user = await host.CreateScimUserAsync(
            "alice",
            cancellationToken,
            $$"""
            ,"externalId":"P-1","urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":
            {"value":"{{first}}","$ref":"../Users/{{first}}"}
            }
            """);

        return ("/Users/" + user, first, second);
    }

    private static string? Manager(
        JsonElement user
    ) => user.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out var enterprise)
        && enterprise.TryGetProperty("manager", out var manager)
            ? manager.GetRawText()
            : null;
}
