namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimAnonymousDiscoveryTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    [Theory]
    [InlineData("/schemas-open/Schemas")]
    [InlineData("/schemas-open/Schemas/" + UserSchema)]
    [InlineData("/types-open/ResourceTypes")]
    [InlineData("/types-open/ResourceTypes/User")]
    public async Task Get_AnonymousCallerOnAnOpenedEndpoint_ReturnsTheDocument(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await SendAnonymouslyAsync(host, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/schemas-open/ResourceTypes")]
    [InlineData("/schemas-open/ResourceTypes/User")]
    [InlineData("/types-open/Schemas")]
    [InlineData("/types-open/Schemas/" + UserSchema)]
    public async Task Get_AnonymousCallerWhereOnlyTheOtherEndpointIsOpened_Returns401(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await SendAnonymouslyAsync(host, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy { DiscoveryTypes = [ScimIdentityResourceTypes.User] },
        cancellationToken,
        routes =>
        {
            routes
                .MapGroup("/schemas-open")
                .MapScimDiscovery(allowAnonymousSchemas: true);

            routes
                .MapGroup("/types-open")
                .MapScimDiscovery(allowAnonymousResourceTypes: true);
        });

    private static Task<HttpResponseMessage> SendAnonymouslyAsync(
        ScimProviderTestHost host,
        string path,
        CancellationToken cancellationToken
    ) => host.Client.GetAsync(new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative), cancellationToken);
}
