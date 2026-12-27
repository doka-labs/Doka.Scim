using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Patch_FieldWhileTheUserChangesWithoutAPrecondition_Returns200AndKeepsBothChanges()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var scim = host.Scim;
        var patches = 0;
        policy.BeforeResolve = (operation, token) => operation == ScimProvisioningOperation.Patch
            && Interlocked.Increment(ref patches) == 2
                ? scim.ReadAsync(
                    HttpMethod.Patch,
                    "/Users/" + id,
                    HttpStatusCode.OK,
                    token,
                    """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"replace","path":"title","value":"Concurrent"}]}
                    """)
                : Task.CompletedTask;

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Renamed",
            user
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            "Concurrent",
            user
                .GetProperty("title")
                .GetString());
    }

    [Theory]
    [InlineData(null, false, HttpStatusCode.Conflict)]
    [InlineData("\"k-1\"", false, HttpStatusCode.Conflict)]
    [InlineData(null, true, HttpStatusCode.PreconditionFailed)]
    public async Task Patch_EmptyMergePatchWhileTheKeyMovesToAnotherUser_ConfirmsNeitherUser(
        string? idempotencyKey,
        bool conditional,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var alice = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var bob = await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        var tag = (await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken)).EntityTag;
        var scim = host.Scim;
        var arrivals = 0;
        policy.BeforeResolve = async (operation, token) =>
        {
            // WHY: The channel authorizes the PATCH once the key is resolved and before it reads the body.
            if (operation != ScimProvisioningOperation.Patch
                || Interlocked.Increment(ref arrivals) != 1)
            {
                return;
            }

            await SetKeyAsync(scim, alice, "P-3", token);
            await SetKeyAsync(scim, bob, "P-1", token);
        };

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            EmptyPatch,
            idempotencyKey: idempotencyKey,
            ifMatch: conditional
                ? tag
                : null);

        // Assert
        Assert.Equal(expected, answer.Status);
        Assert.False(answer.Body.TryGetProperty("login", out _));
    }

    [Fact]
    public async Task Put_WhileAnUnmappedAttributeChangesWithoutAPrecondition_Returns409AndKeepsTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var scim = host.Scim;
        var replacements = 0;
        policy.BeforeResolve = (operation, token) => operation == ScimProvisioningOperation.Replace
            && Interlocked.Increment(ref replacements) == 2
                ? scim.ReadAsync(
                    HttpMethod.Patch,
                    "/Users/" + id,
                    HttpStatusCode.OK,
                    token,
                    """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"replace","path":"title","value":"Concurrent"}]}
                    """)
                : Task.CompletedTask;

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"personnelNumber":"P-1","login":"alice","display":"Alicia"}""");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Equal(
            ("concurrent-change", "The record changed while the request ran."),
            (Text(answer.Body, "code"), Text(answer.Body, "detail")));

        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            ("Concurrent", "Alice"),
            (user
                .GetProperty("title")
                .GetString(), user
                .GetProperty("displayName")
                .GetString()));
    }

    [Fact]
    public async Task Patch_MemberKeysWhileANestedGroupJoinsWithoutAPrecondition_Returns409AndKeepsTheNestedGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var inner = await CreateScimGroupAsync(host, """{"displayName":"Inner" """, cancellationToken);
        var team = await CreateScimGroupAsync(host, """{"displayName":"Team","externalId":"G-1" """, cancellationToken);
        var scim = host.Scim;
        var patches = 0;
        policy.BeforeResolve = (operation, token) => operation == ScimProvisioningOperation.Patch
            && Interlocked.Increment(ref patches) == 2
                ? scim.ReadAsync(
                    HttpMethod.Patch,
                    "/Groups/" + team,
                    HttpStatusCode.OK,
                    token,
                    $$"""
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"add","path":"members","value":[{"value":"{{inner}}","type":"Group"}]}]}
                    """)
                : Task.CompletedTask;

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/groups/G-1",
            cancellationToken,
            """{"members":["P-1"]}""");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Equal(
            ("concurrent-change", "The record changed while the request ran."),
            (Text(answer.Body, "code"), Text(answer.Body, "detail")));

        var group = await host.ReadScimAsync("/Groups/" + team, cancellationToken);
        Assert.Equal(
            [inner],
            group
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString()));
    }

    private static Task<JsonElement> SetKeyAsync(
        ScimProviderTestHost scim,
        string id,
        string key,
        CancellationToken cancellationToken
    ) => scim.ReadAsync(
        HttpMethod.Patch,
        "/Users/" + id,
        HttpStatusCode.OK,
        cancellationToken,
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"externalId","value":"
        """.TrimEnd()
        + key
        + "\"}]}");
}
