namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimIgnoredRequestBodyTests
{
    private const string Malformed = "{\"schemas\":";

    public static TheoryData<string, string, string?, HttpStatusCode> BodiesOfReadingMethods()
    {
        var data = new TheoryData<string, string, string?, HttpStatusCode>();
        foreach (var (method, status) in (ReadingMethod[])
            [
                new ReadingMethod("GET", HttpStatusCode.OK),
                new ReadingMethod("HEAD", HttpStatusCode.OK),
                new ReadingMethod("OPTIONS", HttpStatusCode.NoContent),
            ])
        {
            foreach (var mediaType in (string?[])["text/plain", "", null, "application/scim+json"])
            {
                data.Add(method, "/Users/{id}", mediaType, status);
            }

            data.Add(method, "/Users", "text/plain", status);
            data.Add(method, "/ResourceTypes", "text/plain", status);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(BodiesOfReadingMethods))]
    public async Task Send_BodyOnAReadingMethod_AnswersLikeTheSameRequestWithoutBody(
        string method,
        string target,
        string? mediaType,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = target.Replace(
            "{id}",
            (await host.CreateUserAsync("read", cancellationToken)).Id(),
            StringComparison.Ordinal);

        using var expected = await host.ExchangeAsync(new HttpMethod(method), path, cancellationToken);
        var expectedBody = await expected.Content.ReadAsStringAsync(cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            Malformed,
            mediaType);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);

        Assert.Equal(expected.Content.Headers.ContentType, response.Content.Headers.ContentType);
        Assert.Equal(expectedBody, body);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("application/scim+json")]
    public async Task DeleteUser_MalformedBodyOfAnyMediaType_StillDeletesTheResource(
        string? mediaType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("leaving", cancellationToken)).Id();

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Delete, path, cancellationToken, Malformed, mediaType);

        using var following = await host.SendAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, following.StatusCode);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("")]
    public async Task GetUser_BodyOfAnUnsupportedMediaType_ReturnsTheUnchangedResource(
        string mediaType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("read", cancellationToken)).Id();
        var before = await host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        const string replacement =
            $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"read","displayName":"Changed"}""";

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken, replacement, mediaType);
        var answer = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before.GetRawText(), answer.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    /// <summary>A reading method with the status it answers with.</summary>
    private sealed record ReadingMethod(
        string Method,
        HttpStatusCode Status
    );
}
