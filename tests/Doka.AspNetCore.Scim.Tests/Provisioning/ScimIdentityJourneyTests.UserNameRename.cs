namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly string[] s_renamePatchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task WriteUser_UserNameOfAnotherUserInAnotherCase_Returns409UniquenessWithoutChange(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateResourceAsync("Users", InternationalUser("rename-taken"), "cache", cancellationToken);
        var (id, _) = await CreateResourceAsync(
            "Users",
            InternationalUser("rename-subject"),
            "cache",
            cancellationToken);

        // Act
        using var refused = await RenameUserAsync(method, id, "RENAME-TAKEN", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "uniqueness",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        Assert.Equal("rename-subject", await ReadUserNameAsync(id, cancellationToken));
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task WriteUser_FreeUserName_RenamesTheUser(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateResourceAsync("Users", InternationalUser("rename-taken"), "cache", cancellationToken);
        var (id, _) = await CreateResourceAsync(
            "Users",
            InternationalUser("rename-subject"),
            "cache",
            cancellationToken);

        // Act
        using var renamed = await RenameUserAsync(method, id, "rename-free", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal("rename-free", await ReadUserNameAsync(id, cancellationToken));
    }

    private Task<HttpResponseMessage> RenameUserAsync(
        string method,
        string id,
        string userName,
        CancellationToken cancellationToken
    ) => method == "PUT"
        ? SendAsync(HttpMethod.Put, "Users/" + id, "cache", InternationalUser(userName), cancellationToken)
        : SendAsync(
            HttpMethod.Patch,
            "Users/" + id,
            "cache",
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_renamePatchSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path = "userName",
                            value = userName,
                        },
                    },
                }),
            cancellationToken);

    private async Task<string?> ReadUserNameAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        using var stored = await SendAsync(HttpMethod.Get, "Users/" + id, "cache", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, stored.StatusCode);
        using var user = await ReadAsync(stored, cancellationToken);

        return user
            .RootElement
            .GetProperty("userName")
            .GetString();
    }
}
