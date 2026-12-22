namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public async Task PostGroup_BlankDisplayName_Returns400InvalidValue(
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var reply = await SendAsync(HttpMethod.Post, "Groups", "cache", NamedGroup(name), cancellationToken);

        // Assert
        await AssertGroupNameRefusedAsync(reply, cancellationToken);
    }

    [Theory]
    [InlineData("PUT", "")]
    [InlineData("PUT", " ")]
    [InlineData("PATCH", "")]
    [InlineData("PATCH", " ")]
    public async Task ChangeGroup_BlankDisplayName_Returns400InvalidValueAndKeepsTheName(
        string method,
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateResourceAsync("Groups", NamedGroup("Editors"), "cache", cancellationToken);
        var path = "Groups/" + id;
        var body = method == "PUT"
            ? NamedGroup(name)
            : new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                ["Operations"] = new JsonArray(
                    new JsonObject { ["op"] = "replace", ["path"] = "displayName", ["value"] = name }),
            }.ToJsonString();

        // Act
        using var reply = await SendAsync(new HttpMethod(method), path, "cache", body, cancellationToken);

        // Assert
        await AssertGroupNameRefusedAsync(reply, cancellationToken);
        using var stored = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        using var group = await ReadAsync(stored, cancellationToken);
        Assert.Equal(
            "Editors",
            group
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    private static string NamedGroup(
        string name
    ) => new JsonObject
    {
        ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
        ["displayName"] = name,
    }.ToJsonString();

    private static async Task AssertGroupNameRefusedAsync(
        HttpResponseMessage reply,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
        using var error = await ReadAsync(reply, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }
}
