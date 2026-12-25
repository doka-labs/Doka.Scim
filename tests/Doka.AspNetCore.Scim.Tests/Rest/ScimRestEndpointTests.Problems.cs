using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Get_KeyOfNoUser_AnswersAProblemDetailOfRfc9457()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-2", cancellationToken);

        // Assert
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            ["detail", "status", "title", "type"],
            answer
                .Body
                .EnumerateObject()
                .Select(member => member.Name)
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.Equal(
            "about:blank",
            answer
                .Body
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "Not Found",
            answer
                .Body
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            404,
            answer
                .Body
                .GetProperty("status")
                .GetInt32());

        Assert.Equal(
            "Record not found.",
            answer
                .Body
                .GetProperty("detail")
                .GetString());
    }

    [Fact]
    public async Task Get_WithoutAuthentication_Returns401ProblemWithAWwwAuthenticateChallenge()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, answer.Status);
        Assert.False(string.IsNullOrWhiteSpace(answer.Headers.GetValueOrDefault("WWW-Authenticate")));
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            401,
            answer
                .Body
                .GetProperty("status")
                .GetInt32());
    }

    [Fact]
    public async Task Get_WithoutAuthenticationWhileAScimChannelAcceptsBasic_DoesNotNameBasic()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            ScimCallerCredentialsTests.OktaBasicPolicy());

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal("Bearer", answer.Headers.GetValueOrDefault("WWW-Authenticate"));
    }

    [Fact]
    public async Task Trace_Record_Returns405ProblemNamingTheAllowedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Trace, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, answer.Status);
        Assert.Equal(CreationMethods, answer.Headers["Allow"]);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            "Method Not Allowed",
            answer
                .Body
                .GetProperty("title")
                .GetString());
    }

    [Fact]
    public async Task Put_BodyThatIsNoJson_Returns400Problem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, "{");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal("malformed-body", Text(answer.Body, "code"));
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Put_RecordThatFailsTheScimSchema_Returns422ProblemWithTheScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":7}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            ("invalid-row", "invalidValue", "The record is invalid"),
            (Text(answer.Body, "code"), Text(answer.Body, "scimType"), Text(answer.Body, "title")));

        Assert.Equal("The resource does not satisfy its schema.", Text(answer.Body, "detail"));
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Put_SecondReplacementOfARecordWithoutOptionalFields_ReturnsTheRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace"}""");

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace2"}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "grace2",
            answer
                .Body
                .GetProperty("login")
                .GetString());

        Assert.False(answer.Body.TryGetProperty("name", out _));
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.Status);
    }

    [Fact]
    public async Task Put_ScimJsonMediaType_Returns415ProblemAndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-7",
            cancellationToken,
            """{"login":"grace"}""",
            "application/scim+json");

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, answer.Status);
        Assert.False(answer.Headers.ContainsKey("Accept-Encoding"));
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal("The request media type is unsupported.", Text(answer.Body, "detail"));
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Patch_KeyFieldSetToNull_Returns422AndKeepsTheKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"personnelNumber":null}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal(
            ("missing-key", GuideType + "missing-key"),
            (Text(answer.Body, "code"), Text(answer.Body, "type")));

        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.Status);
    }

    [Fact]
    public async Task MapScimRest_HostWithoutAnIdempotencyStore_FailsTheStart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.RemoveAll<IScimIdempotencyStore>(),
        };

        // Act
        var error = await Record.ExceptionAsync(() => ScimRestTestHost.StartAsync(cancellationToken, policy));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("IScimIdempotencyStore", failure.Message, StringComparison.Ordinal);
    }
}
