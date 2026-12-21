namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task GetAsyncResult_DeferredUserCreationOnAnOktaConnection_CreatesTheUserWithoutAPassword()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.Profile = ScimCompatibilityProfile.Okta;
        var txn = await AcceptAsync("Users", PasswordUser("okta-deferred"), cancellationToken);
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.False(await HasPasswordAsync("okta-deferred", cancellationToken));
    }

    [Fact]
    public async Task GetAsyncResult_DeferredUserCreationOnADefaultConnection_StoresThePassword()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptAsync("Users", PasswordUser("default-deferred"), cancellationToken);
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.True(await HasPasswordAsync("default-deferred", cancellationToken));
    }

    private static string PasswordUser(
        string userName
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}",
         "password":"Okta-Placeholder-2026!"}
        """;

    private async Task<bool> HasPasswordAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();

        return await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimUser>()
            .AnyAsync(user => user.UserName == userName && user.PasswordVerifier != null, cancellationToken);
    }
}
