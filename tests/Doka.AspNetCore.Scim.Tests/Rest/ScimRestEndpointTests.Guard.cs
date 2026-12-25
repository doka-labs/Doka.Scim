using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Get_ConnectionWithoutTls_Returns403AsProblemDetail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            TransportSecurity = true,
            TransportConfirmed = false,
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.Forbidden, "application/problem+json"), (answer.Status, answer.MediaType));
        Assert.Equal("Forbidden", Text(answer.Body, "title"));
        Assert.Equal("This service requires a connection secured with TLS.", Text(answer.Body, "detail"));
    }

    [Fact]
    public async Task Get_HostCodeThrowsAnUnexpectedException_Returns500AsProblemDetailWithoutItsText()
    {
        // Arrange
        const string secret = "host-internal-7d41";
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            BeforeResolve = (_, _) => throw new InvalidOperationException(secret),
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(
            (HttpStatusCode.InternalServerError, "application/problem+json"),
            (answer.Status, answer.MediaType));

        Assert.StartsWith("The request could not be completed.", Text(answer.Body, "detail"), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, answer.Text, StringComparison.Ordinal);
    }
}
