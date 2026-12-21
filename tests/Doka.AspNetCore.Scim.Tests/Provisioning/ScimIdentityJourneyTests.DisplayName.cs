namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EmptyLabelUser = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:"""
        + """User"],"userName":"label-test","displayName":"","nickName":""}""";

    [Fact]
    public async Task PostUser_EmptyDisplayName_OmitsTheDisplayNameButKeepsTheEmptyNickName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", "cache", EmptyLabelUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var identity = await ReadAsync(created, cancellationToken);
        AssertEmptyLabels(identity.RootElement);
    }

    [Theory]
    [InlineData("read")]
    [InlineData("search")]
    [InlineData("replace")]
    [InlineData("patch")]
    public async Task ReturnUser_StoredEmptyDisplayName_OmitsTheDisplayNameButKeepsTheEmptyNickName(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateResourceAsync("Users", EmptyLabelUser, "cache", cancellationToken);
        var path = "Users/" + id;

        // Act
        using var reply = operation switch
        {
            "read" => await SendAsync(
                HttpMethod.Get,
                path + "?attributes=displayName,nickName",
                "cache",
                cancellationToken),
            "search" => await SendAsync(
                HttpMethod.Get,
                "Users?startIndex=1&attributes=displayName,nickName",
                "cache",
                cancellationToken),
            "replace" => await SendAsync(HttpMethod.Put, path, "cache", EmptyLabelUser, cancellationToken),
            _ => await SendAsync(
                HttpMethod.Patch,
                path + "?attributes=displayName,nickName",
                "cache",
                """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + """{"op":"replace","path":"active","value":true}]}""",
                cancellationToken),
        };

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        using var result = await ReadAsync(reply, cancellationToken);
        AssertEmptyLabels(
            operation == "search"
                ? Assert.Single(
                    result
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                : result.RootElement);
    }

    private static void AssertEmptyLabels(
        JsonElement user
    )
    {
        Assert.Equal(
            "",
            user
                .GetProperty("nickName")
                .GetString());

        Assert.False(user.TryGetProperty("displayName", out _));
    }
}
