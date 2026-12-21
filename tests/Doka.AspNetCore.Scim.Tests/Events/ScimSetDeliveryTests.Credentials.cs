namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(-3600)]
    public async Task PostPoll_BearerTokenExpiredOrWithoutIssuerAudienceAndExpiry_Returns401(
        int? lifetimeSeconds
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = BearerPoll(host, lifetimeSeconds);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostPoll_BearerTokenWithIssuerAudienceAndALiveExpiry_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var request = BearerPoll(host, 3600);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static HttpRequestMessage BearerPoll(
        SetHost host,
        int? lifetimeSeconds
    )
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(PollPath, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        if (lifetimeSeconds is { } lifetime)
        {
            request.Headers.Add(
                "X-Test-Token-Expires",
                host
                    .Clock
                    .GetUtcNow()
                    .AddSeconds(lifetime)
                    .ToUnixTimeSeconds()
                    .ToString(CultureInfo.InvariantCulture));
        }

        request.Content = new StringContent("""{"returnImmediately":true}""", Encoding.UTF8, "application/json");

        return request;
    }
}
