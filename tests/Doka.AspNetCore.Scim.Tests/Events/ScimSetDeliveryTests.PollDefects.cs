namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"returnImmediately":"yes"}""")]
    [InlineData("""{"ack":"a1","returnImmediately":true}""")]
    public async Task PostPoll_PollDocumentWithAnyDefect_Returns400WithoutContent(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        using var response = await host.PostJsonAsync(PollPath, body, cancellationToken);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(content);
    }
}
