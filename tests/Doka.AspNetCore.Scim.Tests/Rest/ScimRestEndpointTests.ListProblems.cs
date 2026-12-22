using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("unknown=x")]
    [InlineData("Login=alice")]
    [InlineData("id=x")]
    [InlineData("members=P-1")]
    [InlineData("login=alice&login=bob")]
    [InlineData("filter=userName%20eq%20%22alice%22")]
    [InlineData("sortBy=unknown")]
    [InlineData("sortOrder=descending")]
    [InlineData("sortBy=login&sortOrder=down")]
    [InlineData("modifiedSince=yesterday")]
    public async Task List_InvalidParameter_Returns400Problem(
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?" + query, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "application/problem+json"), (answer.Status, answer.MediaType));
    }

    [Theory]
    [InlineData("person=x")]
    [InlineData("sortBy=person")]
    [InlineData("enabled=yes")]
    public async Task List_FieldTheParameterCannotCompare_Returns400Problem(
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: ListChannel);
        await host.CreateScimUserAsync("alice", cancellationToken, ""","externalId":"P-1" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?" + query, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "application/problem+json"), (answer.Status, answer.MediaType));
    }

    [Theory]
    [InlineData("display=Alice")]
    [InlineData("sortBy=display")]
    public async Task List_FieldTheChannelMayNotRead_Returns400ProblemLikeAnUnknownField(
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        policy.CanReadField = (_, field) => !string.Equals(field, "displayName", StringComparison.OrdinalIgnoreCase);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?" + query, cancellationToken);
        var unknown = await host.SendAsync(HttpMethod.Get, "/users?unknown=Alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal(Text(unknown.Body, "detail"), Text(answer.Body, "detail"));
    }

    [Fact]
    public async Task List_ChannelThatMayNotReadTheIds_Returns404Problem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        policy.CanReadField = (_, field) => !string.Equals(field, "id", StringComparison.OrdinalIgnoreCase);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?login=alice", cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.NotFound, "application/problem+json"), (answer.Status, answer.MediaType));
    }

    [Fact]
    public async Task List_CallerWithoutTheSearchGrant_Returns404Problem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        policy.DeniedOperations.Add(ScimProvisioningOperation.Search);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?login=alice", cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.NotFound, "application/problem+json"), (answer.Status, answer.MediaType));
    }

    [Fact]
    public async Task List_CursorWithAnotherSort_Returns400InvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        var first = await host.SendAsync(HttpMethod.Get, "/users?sortBy=login&count=1&cursor=", cancellationToken);
        var cursor = Text(first.Body, "nextCursor") ?? throw new InvalidOperationException("No next page.");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users?sortBy=login&sortOrder=descending&count=1&cursor=" + Uri.EscapeDataString(cursor),
            cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "invalidCursor"), (answer.Status, Text(answer.Body, "scimType")));
    }

    [Fact]
    public async Task List_RequestTargetOverTheLimit_Returns414Problem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services
                => services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = 80 }),
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users?login=" + new string('a', 80), cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.RequestUriTooLong, "application/problem+json"), (answer.Status, answer.MediaType));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task List_MethodTheCollectionDoesNotServe_Returns405WithAllowAndChangesNothing(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users",
            cancellationToken,
            method == "DELETE"
                ? null
                : """{"personnelNumber":"P-1","login":"changed"}""");

        // Assert
        Assert.Equal((HttpStatusCode.MethodNotAllowed, "GET, HEAD, OPTIONS"), (answer.Status, answer.Headers["Allow"]));

        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal("alice", Text(user, "userName"));
    }
}
