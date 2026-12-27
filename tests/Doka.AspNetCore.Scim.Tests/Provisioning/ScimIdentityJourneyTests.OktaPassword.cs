namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string CreationPasswordText = "Okta-Placeholder-2026!";

    [Theory]
    [InlineData("POST")]
    [InlineData("BULK")]
    public async Task CreateUser_OktaConnectionWithAPassword_CreatesTheUserWithoutAPassword(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Okta, cancellationToken);

        // Act
        using var response = await CreateUserWithPasswordAsync(method, "okta-" + method, cancellationToken);

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        Assert.False(await HasPasswordAsync("okta-" + method, cancellationToken));
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default, "POST")]
    [InlineData(ScimCompatibilityProfile.Default, "BULK")]
    [InlineData(ScimCompatibilityProfile.Entra, "POST")]
    public async Task CreateUser_ConnectionWithoutTheOktaProfile_StoresThePassword(
        ScimCompatibilityProfile profile,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);
        var name = profile + "-" + method;

        // Act
        using var response = await CreateUserWithPasswordAsync(method, name, cancellationToken);

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        Assert.True(await HasPasswordAsync(name, cancellationToken));
    }

    [Fact]
    public async Task PatchUser_PasswordOnAnOktaConnection_StoresThePassword()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Okta, cancellationToken);
        using var created = await CreateUserWithPasswordAsync("POST", "okta-sync", cancellationToken);
        var id = (await ReadAsync(created, cancellationToken))
            .RootElement
            .GetProperty("id")
            .GetString();

        // Act
        using var patched = await SendAsync(
            HttpMethod.Patch,
            "/lifecycle/Users/" + id,
            "source-a",
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"password","value":"{{CreationPasswordText}}"}]}
            """,
            cancellationToken);

        // Assert
        Assert.True(patched.IsSuccessStatusCode);
        Assert.True(await HasPasswordAsync("okta-sync", cancellationToken));
    }

    private Task<HttpResponseMessage> CreateUserWithPasswordAsync(
        string method,
        string userName,
        CancellationToken cancellationToken
    )
    {
        var user = $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}",
             "password":"{{CreationPasswordText}}","active":true}
            """;

        return method == "BULK"
            ? SendAsync(
                HttpMethod.Post,
                "/lifecycle/Bulk",
                "source-a",
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
                 "Operations":[{"method":"POST","path":"/Users","bulkId":"u","data":{{user}}}]}
                """,
                cancellationToken)
            : SendAsync(HttpMethod.Post, "/lifecycle/Users", "source-a", user, cancellationToken);
    }

    private async Task<bool> HasPasswordAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();

        return await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimUser>()
            .AnyAsync(user => user.UserName == userName && user.PasswordVerifier != null, cancellationToken);
    }
}
