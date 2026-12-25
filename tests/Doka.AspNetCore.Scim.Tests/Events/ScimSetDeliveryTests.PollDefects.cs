namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    /// <summary>Checks that the answer explains its status in a SCIM error body.</summary>
    private static async Task AssertScimErrorAsync(
        HttpResponseMessage response,
        string status,
        CancellationToken cancellationToken,
        string? detail = null
    )
    {
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            status,
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        var actual = Text(error.RootElement, "detail");
        Assert.False(string.IsNullOrEmpty(actual));
        if (detail is not null)
        {
            Assert.Equal(detail, actual);
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"returnImmediately":"yes"}""")]
    [InlineData("""{"ack":"a1","returnImmediately":true}""")]
    public async Task PostPoll_PollDocumentWithAnyDefect_Returns400WithAScimError(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        using var response = await host.PostJsonAsync(PollPath, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertScimErrorAsync(response, "400", cancellationToken, "The SET polling request is invalid.");
    }
}
