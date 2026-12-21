using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string Team = """{"title":"Team","members":["P-2"]}""";

    [Fact]
    public async Task Post_GroupWhoseAnswerFailedAfterTheCreation_AnswersTheRetryAsCreated()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var failed = await FailTheFirstRenderingAsync(host, policy, cancellationToken);

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/groups/G-1", cancellationToken, Team, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.Status);
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal(ScimProviderTestHost.BasePath + "/hr/groups/G-1", retry.Location);
        Assert.Equal(
            1,
            (await host.ReadScimAsync("/Groups", cancellationToken))
            .GetProperty("totalResults")
            .GetInt32());
    }

    [Fact]
    public async Task Post_GroupWhoseAnswerFailedAfterTheCreation_RefusesTheKeyForAnotherBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await FailTheFirstRenderingAsync(host, policy, cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Other","members":["P-2"]}""",
            null,
            "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal(
            IdempotencyType + "reused",
            answer
                .Body
                .GetProperty("type")
                .GetString());
    }

    /// <summary>
    ///     Creates a group by POST whose creation commits while reading the key of its member fails with 503.
    /// </summary>
    private static async Task<ScimRestAnswer> FailTheFirstRenderingAsync(
        ScimRestTestHost host,
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    )
    {
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        var reads = 0;
        policy.BeforeResolve = (operation, _) => operation == ScimProvisioningOperation.Read
            && Interlocked.Increment(ref reads) == 1
                ? throw new ScimProtocolException(ScimHttpStatusCodes.ServiceUnavailable, null, "Busy.")
                : Task.CompletedTask;

        return await host.SendAsync(HttpMethod.Post, "/groups/G-1", cancellationToken, Team, null, "\"k-1\"");
    }
}
