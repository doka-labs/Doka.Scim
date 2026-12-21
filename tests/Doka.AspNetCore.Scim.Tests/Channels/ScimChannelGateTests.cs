using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Channels;

public sealed class ScimChannelGateTests
{
    private const string Bob = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob"}
        """;

    [Theory]
    [InlineData(ScimChannelOperations.Read, "GET", false)]
    [InlineData(ScimChannelOperations.Read, "GET", true)]
    [InlineData(ScimChannelOperations.Create, "POST", true)]
    [InlineData(ScimChannelOperations.Replace, "PUT", false)]
    [InlineData(ScimChannelOperations.Patch, "PATCH", false)]
    [InlineData(ScimChannelOperations.Delete, "DELETE", false)]
    public async Task Request_OperationTheChannelDoesNotList_Returns403AndKeepsTheUser(
        ScimChannelOperations missing,
        string method,
        bool collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All & ~missing);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);
        var body = method switch
        {
            "POST" or "PUT" => Bob,
            "PATCH" => ScimChannelHttp.Patch("displayName", "Renamed"),
            _ => null,
        };

        // Act
        var (status, _) = await host.AnswerAsync(
            new HttpMethod(method),
            collection
                ? "/Users"
                : "/Users/" + id,
            cancellationToken,
            body);

        policy.ChannelOf = null;
        var stored = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(
            "Alice",
            stored
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Request_OperationsTheChannelLists_SucceedForTheChannel()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var (readStatus, _) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var (searchStatus, _) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);
        var (patchStatus, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            ScimChannelHttp.Patch("displayName", "Renamed"));

        var (createStatus, _) = await host.AnswerAsync(HttpMethod.Post, "/Users", cancellationToken, Bob);

        // Assert
        Assert.Equal(HttpStatusCode.OK, readStatus);
        Assert.Equal(HttpStatusCode.OK, searchStatus);
        Assert.Equal(HttpStatusCode.OK, patchStatus);
        Assert.Equal(HttpStatusCode.Created, createStatus);
    }

    [Fact]
    public async Task Get_CallerMappedToAnotherChannelBeforeRelease_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = (await host.CreateUserAsync("alice", cancellationToken))
            .GetProperty("id")
            .GetString();

        policy.BeforeResolve = (_, _) =>
        {
            policy.ChannelOf = _ => ScimChannelHttp.Restricted;

            return Task.CompletedTask;
        };

        // Act
        var (status, _) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task Get_CallerKeepingItsChannelUntilRelease_ReturnsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = (await host.CreateUserAsync("alice", cancellationToken))
            .GetProperty("id")
            .GetString();

        policy.BeforeResolve = (_, _) =>
        {
            policy.ChannelOf = _ => ScimProviderTestPolicy.TenantId;

            return Task.CompletedTask;
        };

        // Act
        var (status, _) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
    }

    [Fact]
    public async Task Bulk_ChannelWithoutBulk_Returns403ForTheRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All & ~ScimChannelOperations.Bulk);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            ScimChannelHttp.Bulk($$"""{"method":"DELETE","path":"/Users/{{id}}"}"""));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    [Fact]
    public async Task Bulk_SubOperationTheChannelDoesNotList_Returns403ForThatOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All & ~ScimChannelOperations.Delete);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var envelope = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            ScimChannelHttp.Bulk($$"""{"method":"DELETE","path":"/Users/{{id}}"}"""));

        // Assert
        Assert.Equal(
            "403",
            envelope
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task Bulk_SubOperationTheChannelLists_RunsThatOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var envelope = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            ScimChannelHttp.Bulk($$"""{"method":"DELETE","path":"/Users/{{id}}"}"""));

        // Assert
        Assert.Equal(
            "204",
            envelope
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task Patch_ChannelRequiringIfMatchWithoutTheHeader_Returns428()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, requireIfMatch: true);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            ScimChannelHttp.Patch("displayName", "Renamed"));

        // Assert
        Assert.Equal((HttpStatusCode)428, status);
    }

    [Fact]
    public async Task Patch_ChannelNotRequiringIfMatchWithoutTheHeader_ChangesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            ScimChannelHttp.Patch("displayName", "Renamed"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
    }
}
