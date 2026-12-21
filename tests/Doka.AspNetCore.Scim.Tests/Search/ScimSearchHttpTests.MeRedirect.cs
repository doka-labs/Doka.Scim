using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    [Fact]
    public async Task Me_RedirectOnAnExternalStoreWithoutVerification_ReturnsServiceUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var custom = await StartExternalSubjectHostAsync(true, cancellationToken);

        // Act
        using var response = await custom.SendAsync("Me", "alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task Get_OrdinaryReadOnAnExternalStoreWithAnUnverifiedRedirect_ReturnsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var custom = await StartExternalSubjectHostAsync(true, cancellationToken);

        // Act
        using var ordinary = await custom.SendAsync("Users/ACCOUNT", "alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, ordinary.StatusCode);
    }

    [Fact]
    public async Task Me_DirectInputErrorOnAnExternalStoreWithoutVerifier_KeepsTheBadRequestStatus()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var custom = await StartExternalSubjectHostAsync(false, cancellationToken);

        // Act
        using var response = await custom.SendAsync(
            "Me",
            "alice",
            new JsonObject(),
            HttpMethod.Patch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("400", (string?)(await BodyAsync(response, cancellationToken))["status"]);
    }

    private static async Task<ScimSearchHttpTests> StartExternalSubjectHostAsync(
        bool redirect,
        CancellationToken cancellationToken
    )
    {
        var custom = new ScimSearchHttpTests();
        await custom.StartAsync(
            new SearchHostOptions
            {
                ResourceService = new MismatchedIdentityStore(),
                ConfigureServices = services => services.AddSingleton<IScimMeResolver>(new ExternalSubject(redirect)),
            },
            cancellationToken);

        return custom;
    }

    private sealed class ExternalSubject : IScimMeResolver
    {
        private readonly bool _redirect;

        public ExternalSubject(
            bool redirect
        )
        {
            _redirect = redirect;
        }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding("tenant", "source", ScimIdentityResourceTypes.User, "ACCOUNT", _redirect));
    }
}
