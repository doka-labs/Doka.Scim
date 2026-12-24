namespace Doka.AspNetCore.Scim.Tests.Async;

/// <summary>The manager forms of Entra ID in requests that run after their acceptance.</summary>
public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task PatchUser_AsyncEntraManagerIdentifier_StoresTheManager()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEntraProfilesAsync(cancellationToken);
        await ActivateEntraBindingAsync("original", 0, cancellationToken);
        var boss = await CreateUserAsync("boss", cancellationToken);
        var user = await CreateUserAsync("managed", cancellationToken);
        _authority.Profile = ScimCompatibilityProfile.Entra;

        // Act
        var completion = await CompleteAsync(
            HttpMethod.Patch,
            "Users/" + user,
            EntraManagerPatch(boss),
            string.Empty,
            cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(boss, await ReadManagerIdentifierAsync(user, cancellationToken));
    }

    [Fact]
    public async Task PostBulk_AsyncEntraManagerNamingALaterCreate_StoresTheIdentifierOfTheCreatedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithEntraProfilesAsync(cancellationToken);
        await ActivateEntraBindingAsync("original", 0, cancellationToken);
        var user = await CreateUserAsync("managed", cancellationToken);
        _authority.Profile = ScimCompatibilityProfile.Entra;
        var bulk = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
             {"method":"PATCH","path":"/Users/{{user}}","data":{{EntraManagerPatch("bulkId:boss")}} },
             {"method":"POST","path":"/Users","bulkId":"boss","data":{
              "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"new-boss"} }]}
            """;

        // Act
        var completion = await CompleteAsync(HttpMethod.Post, "Bulk", bulk, "/0", cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        var manager = await ReadManagerIdentifierAsync(user, cancellationToken);
        using var created = await SendAsync(HttpMethod.Get, "Users/" + manager, cancellationToken);
        Assert.Equal(
            "new-boss",
            (await ReadAsync(created, cancellationToken))
            .GetProperty("userName")
            .GetString());
    }

    private static string EntraManagerPatch(
        string manager
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"Add","path":"manager","value":"{{manager}}"}]}
        """;

    /// <summary>Has the request accepted, lets it run and returns its signed completion.</summary>
    private async Task<JsonElement> CompleteAsync(
        HttpMethod method,
        string route,
        string body,
        string part,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(method, route, new AsyncSend(body) { Async = true }, cancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var transaction = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        _authority.CanRun = true;

        return await ReadSignedCompletionAsync("AsyncResults/" + transaction + part, cancellationToken);
    }

    private async Task<string?> ReadManagerIdentifierAsync(
        string user,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, "Users/" + user, cancellationToken);

        return (await ReadAsync(read, cancellationToken))
            .GetProperty("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User")
            .GetProperty("manager")
            .GetProperty("value")
            .GetString();
    }
}
