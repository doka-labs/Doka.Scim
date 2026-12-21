namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Get_GatewayAdmitsTheRequestPathItReadsFromTheOperation_ReturnsOk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(UsersOnlyGateway(), cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Get_GatewayRefusesTheRequestPathItReadsFromTheOperation_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(UsersOnlyGateway(), cancellationToken);

        // Act
        var reply = await GetAsync(host, Groups, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    /// <summary>A gateway policy that admits only searches whose HTTP request addresses the Users collection.</summary>
    private static ScimSearchRateOptions UsersOnlyGateway() => new()
    {
        GatewayAdmission = (context, _, _) => Task.FromResult(
            context
                .GetHttpContext()
                ?.Request
                .Path
                .Value
                ?.EndsWith("/Users", StringComparison.Ordinal)
            == true),
    };
}
