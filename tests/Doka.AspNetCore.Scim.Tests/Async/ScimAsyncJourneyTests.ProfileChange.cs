using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Async;

/// <summary>Accepted work keeps the channel of its acceptance and the compatibility profile of that channel.</summary>
public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData("Users", "")]
    [InlineData("Bulk", "/0")]
    public async Task GetAsyncResult_CallerMovedToAnotherProfileBeforeTheRun_RunsUnderTheProfileOfTheAcceptance(
        string target,
        string result
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptUnderTheOktaProfileAsync(target, cancellationToken);
        _authority.Profile = ScimCompatibilityProfile.Default;
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn + result, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.False(await HasPasswordAsync("profile-changed", cancellationToken));
    }

    [Theory]
    [InlineData("Users", "")]
    [InlineData("Bulk", "/0")]
    public async Task GetAsyncResult_ChannelReconfiguredToAnotherProfileBeforeTheRun_CompletesWith403WithoutEffect(
        string target,
        string result
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptUnderTheOktaProfileAsync(target, cancellationToken);
        await RestartWithoutTheOktaProfileAsync(cancellationToken);
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn + result, cancellationToken);

        // Assert
        Assert.Equal(
            "403",
            completion
                .GetProperty("status")
                .GetString());

        ScimTestExchange.AssertError(
            completion.GetProperty("response"),
            "403",
            null,
            "The original provisioning context is unavailable.");

        Assert.False(await HasUserAsync("profile-changed", cancellationToken));
    }

    private Task<string> AcceptUnderTheOktaProfileAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        _authority.Profile = ScimCompatibilityProfile.Okta;
        var user = PasswordUser("profile-changed");
        var body = target == "Bulk"
            ? $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
             {"method":"POST","path":"/Users","bulkId":"user","data":{{user}} }]}
            """
            : user;

        return AcceptAsync(target, body, cancellationToken);
    }

    /// <summary>Restarts the host with the same channels, whose Okta channel no longer selects the profile.</summary>
    private async Task RestartWithoutTheOktaProfileAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder => builder.Services.WithdrawScimTestProfile(ScimCompatibilityProfile.Okta),
            },
            cancellationToken);
    }

    private async Task<bool> HasUserAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();

        return await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimUser>()
            .AnyAsync(user => user.UserName == userName, cancellationToken);
    }
}
