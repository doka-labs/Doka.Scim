namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimCallerCredentialsTests
{
    private const string OktaBasicChannel = "okta-basic";

    [Theory]
    [InlineData("valid")]
    [InlineData("confidential-client")]
    [InlineData("certificate-client")]
    public async Task GetUsers_BearerTokenWithIssuerAudienceAndExpiry_Returns200(
        string token
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(TokenPolicy(), cancellationToken);

        // Act
        using var response = await SendAsync(host, new AuthenticationHeaderValue("Bearer", token), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("without-expiry")]
    [InlineData("expired")]
    [InlineData("without-issuer")]
    [InlineData("without-audience")]
    [InlineData("public-client")]
    [InlineData("public-authorized-party")]
    public async Task GetUsers_BearerTokenWithoutADeterminableLifetimeIssuerAudienceOrClientAuthentication_Returns401(
        string token
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(TokenPolicy(), cancellationToken);

        // Act
        using var response = await SendAsync(host, new AuthenticationHeaderValue("Bearer", token), cancellationToken);

        // Assert
        await AssertRefusedAsync(response, cancellationToken);
    }

    [Fact]
    public async Task GetUsers_BasicCredentials_Returns401()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await SendAsync(host, Basic("client"), cancellationToken);

        // Assert
        await AssertRefusedAsync(response, cancellationToken);
    }

    [Fact]
    public async Task GetUsers_BasicCredentialsOfAnOktaChannelThatAcceptsThem_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    OktaBasicChannel,
                    ScimChannelKind.Scim,
                    ScimChannelOperations.Read,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(ScimTestChannels.Full)
                        .ToList())
                {
                    TenantId = ScimProviderTestPolicy.TenantId,
                    CompatibilityProfile = ScimCompatibilityProfile.Okta,
                    AcceptBasicAuthentication = true,
                },
            ],
            ChannelOf = caller => caller.Identity?.Name == OktaBasicChannel
                ? OktaBasicChannel
                : ScimProviderTestPolicy.TenantId,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await SendAsync(host, Basic(OktaBasicChannel), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static ScimProviderTestPolicy TokenPolicy() => new()
    {
        TokenClaims = token => token switch
        {
            "without-expiry" => Without("exp"),
            "expired" => [.. Without("exp"), new Claim("exp", "946684800")],
            "without-issuer" => Without("iss"),
            "without-audience" => Without("aud"),
            "public-client" => [.. ScimTestTokens.Valid(), new Claim("appidacr", "0")],
            "public-authorized-party" => [.. ScimTestTokens.Valid(), new Claim("azpacr", "0")],
            "confidential-client" => [.. ScimTestTokens.Valid(), new Claim("appidacr", "1")],
            "certificate-client" => [.. ScimTestTokens.Valid(), new Claim("azpacr", "2")],
            _ => ScimTestTokens.Valid(),
        },
    };

    private static Claim[] Without(
        string type
    ) => ScimTestTokens
        .Valid()
        .Where(claim => claim.Type != type)
        .ToArray();

    private static AuthenticationHeaderValue Basic(
        string user
    ) => new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":secret")));

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        AuthenticationHeaderValue authorization,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(ScimProviderTestHost.BasePath + "/Users", UriKind.Relative));

        request.Headers.Authorization = authorization;

        return await host.Client.SendAsync(request, cancellationToken);
    }

    private static async Task AssertRefusedAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEmpty(response.Headers.WwwAuthenticate);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(
            "401",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("Resources", out _));
    }
}
