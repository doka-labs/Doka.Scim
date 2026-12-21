namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    public static TheoryData<string, string> UnsupportedSearchCollectionMethods()
    {
        var rows = new TheoryData<string, string>();
        foreach (var path in new[] { "/search-only/Users", "/search-only/Groups" })
        {
            foreach (var method in new[]
                {
                    "POST",
                    "PUT",
                    "PATCH",
                    "DELETE",
                    "TRACE",
                })
            {
                rows.Add(path, method);
            }
        }

        return rows;
    }

    [Theory]
    [InlineData("/search-only/Users")]
    [InlineData("/search-only/Groups")]
    public async Task OptionsSearchCollection_AnonymousCaller_Returns401WithoutAllowHeader(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var request = new HttpRequestMessage(HttpMethod.Options, new Uri(path, UriKind.Relative));

        // Act
        using var anonymous = await Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Empty(anonymous.Content.Headers.Allow);
    }

    [Theory]
    [InlineData("/search-only/Users")]
    [InlineData("/search-only/Groups")]
    public async Task OptionsSearchCollection_AuthenticatedCaller_Returns204WithTheReadMethods(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var options = await SendAsync(HttpMethod.Options, path, "accounts", cancellationToken);
        var content = await options.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, options.StatusCode);
        Assert.Equal(s_readMethods, options.Content.Headers.Allow);
        Assert.Empty(content);
    }

    [Theory]
    [MemberData(nameof(UnsupportedSearchCollectionMethods))]
    public async Task SendUnsupportedMethod_SearchCollection_Returns405ErrorWithTheReadMethods(
        string path,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(new HttpMethod(method), path, "accounts", cancellationToken);
        using var error = await BodyAsync(refused, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, refused.StatusCode);
        Assert.Equal(s_readMethods, refused.Content.Headers.Allow);
        Assert.Equal("application/scim+json", refused.Content.Headers.ContentType?.MediaType);
        Assert.Equal("405", Text(error.RootElement, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData("/search-only/Users")]
    [InlineData("/search-only/Groups")]
    public async Task SendUnknownMethod_SearchCollection_Returns501Error(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(new HttpMethod("UNRECOGNIZED"), path, "accounts", cancellationToken);
        using var error = await BodyAsync(refused, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, refused.StatusCode);
        Assert.Equal("application/scim+json", refused.Content.Headers.ContentType?.MediaType);
        Assert.Equal("501", Text(error.RootElement, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData("/directory/Users")]
    [InlineData("/directory/Groups")]
    public async Task OptionsWritableCollection_AuthenticatedCaller_Returns204WithPostAmongTheMethods(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var writable = await SendAsync(HttpMethod.Options, path, "accounts", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, writable.StatusCode);
        Assert.Equal(["GET", "HEAD", "POST", "OPTIONS"], writable.Content.Headers.Allow);
    }
}
