namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string OrderUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"order-subject"}""";

    private const string OrderPatch = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"x"}]}""";

    // WHY: The redirect case must observe the 308 itself instead of following it.
    private static readonly HttpClient s_nonRedirectingClient =
        new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

    [Theory]
    [InlineData("media-type", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("size", HttpStatusCode.RequestEntityTooLarge)]
    [InlineData("attributes", HttpStatusCode.BadRequest)]
    public async Task PutMe_RequestRefusedBeforeTheStore_ReturnsTheErrorWithThePermanentLocation(
        string refusal,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("order-subject", cancellationToken);

        // Act
        using var response = await SendRefusedPutAsync("Me", refusal, cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(location, response.Headers.Location);
    }

    [Theory]
    [InlineData("media-type", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("size", HttpStatusCode.RequestEntityTooLarge)]
    [InlineData("attributes", HttpStatusCode.BadRequest)]
    public async Task PutUser_RequestRefusedBeforeTheStore_ReturnsTheErrorWithoutLocation(
        string refusal,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("order-resource", cancellationToken);

        // Act
        using var response = await SendRefusedPutAsync(
            location.AbsolutePath["/scim/v2/".Length..],
            refusal,
            cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task PutUser_CallerWithoutAccessSendingAnUnsupportedMediaType_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("order-hidden", cancellationToken);

        // Act
        using var response = await SendWithContentTypeAsync(
            HttpMethod.Put,
            location.AbsolutePath["/scim/v2/".Length..],
            "outsider",
            OrderUser,
            "text/plain",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "404",
            error
                .RootElement
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task PatchUser_DisabledPatchSendingAnUnsupportedMediaType_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var item = await CreateCapabilityUserAsync(cancellationToken);

        // Act
        using var response = await SendWithContentTypeAsync(
            HttpMethod.Patch,
            FeaturesPrefix + item,
            "features",
            OrderPatch,
            "text/plain",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "PATCH is disabled.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    [Fact]
    public async Task PutMe_RedirectingSubjectSendingAnUnsupportedMediaType_Returns308WithoutReadingTheBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subject = await RedirectedSubject.CreateAsync(this, "PUT", cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Put, subject.Alias);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        request.Content = new StringContent(OrderUser, Encoding.UTF8, "text/plain");

        // Act
        using var response = await s_nonRedirectingClient.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PermanentRedirect, response.StatusCode);
        Assert.Equal(subject.Destination, response.Headers.Location);
    }

    private Task<HttpResponseMessage> SendRefusedPutAsync(
        string path,
        string refusal,
        CancellationToken cancellationToken
    ) => refusal switch
    {
        "media-type" => SendWithContentTypeAsync(
            HttpMethod.Put,
            path,
            "source-a",
            OrderUser,
            "text/plain",
            cancellationToken),
        "size" => SendWithContentTypeAsync(
            HttpMethod.Put,
            path,
            "source-a",
            new string(' ', 10 * 1024 * 1024 + 1),
            "application/scim+json",
            cancellationToken),
        _ => SendWithContentTypeAsync(
            HttpMethod.Put,
            path + "?attributes=emails%5Btype",
            "source-a",
            OrderUser,
            "application/scim+json",
            cancellationToken),
    };

    private async Task<HttpResponseMessage> SendWithContentTypeAsync(
        HttpMethod method,
        string path,
        string principal,
        string body,
        string mediaType,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", principal);
        request.Headers.Accept.ParseAdd("application/json");
        request.Content = new StringContent(body, Encoding.UTF8, mediaType);

        return await Client.SendAsync(request, cancellationToken);
    }
}
