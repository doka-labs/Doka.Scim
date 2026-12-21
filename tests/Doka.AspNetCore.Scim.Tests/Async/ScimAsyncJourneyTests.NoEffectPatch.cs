using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string ShownUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"shown","displayName":"Shown"}""";

    private const string RemoveAbsentNickName =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"remove","path":"nickName"}]}""";

    private const string ReplaceWithTheShownName =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"Shown"}]}""";

    [Theory]
    [InlineData(RemoveAbsentNickName)]
    [InlineData(ReplaceWithTheShownName)]
    public async Task PatchUser_AsyncChangeWithoutEffectUnderAnObsoleteIfMatch_CompletesWith412WithoutEffect(
        string patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, version) = await CreateShownUserAsync(cancellationToken);

        // Act
        var completion = await RunConditionalPatchAsync(path, patch, "W/\"obsolete\"", cancellationToken);
        using var after = await SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(
            "412",
            completion
                .GetProperty("status")
                .GetString());

        ScimTestExchange.AssertError(
            completion.GetProperty("response"),
            "412",
            null,
            "A request precondition was not met.");

        Assert.Equal(version, after.Headers.ETag?.ToString());
    }

    [Theory]
    [InlineData(RemoveAbsentNickName)]
    [InlineData(ReplaceWithTheShownName)]
    public async Task PatchUser_AsyncChangeWithoutEffectUnderTheCurrentIfMatch_CompletesWith200AndKeepsTheVersion(
        string patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, version) = await CreateShownUserAsync(cancellationToken);

        // Act
        var completion = await RunConditionalPatchAsync(path, patch, version, cancellationToken);
        using var after = await SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(version, after.Headers.ETag?.ToString());
    }

    private async Task<(string Path, string Version)> CreateShownUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", ShownUser, cancellationToken);
        var user = await ReadAsync(created, cancellationToken);

        return ("Users/" + user.Id(), Assert
            .IsType<EntityTagHeaderValue>(created.Headers.ETag, exactMatch: false)
            .ToString());
    }

    private async Task<JsonElement> RunConditionalPatchAsync(
        string path,
        string patch,
        string condition,
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Patch,
            path,
            new AsyncSend(patch)
            {
                Async = true,
                Condition = condition,
            },
            cancellationToken);

        if (accepted.StatusCode != HttpStatusCode.Accepted)
        {
            throw new InvalidOperationException("The conditional patch was not accepted.");
        }

        _authority.CanRun = true;

        return await ReadSignedCompletionAsync(
            "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);
    }
}
