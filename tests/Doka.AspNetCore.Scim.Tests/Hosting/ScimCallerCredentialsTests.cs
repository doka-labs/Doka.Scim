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
        var policy = OktaBasicPolicy();
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await SendAsync(host, Basic(OktaBasicChannel), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetUsers_BasicCredentialsOfACallerWithoutAChannel_Returns401()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { ChannelOf = _ => "no-such-channel" };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await SendAsync(host, Basic("client"), cancellationToken);

        // Assert
        await AssertRefusedAsync(response, cancellationToken);
    }

    [Fact]
    public async Task GetUsers_NoCredentialsWhileAChannelAcceptsBasic_NamesBothSchemes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(OktaBasicPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken, authenticated: false);

        // Assert
        await AssertRefusedAsync(response, cancellationToken);
        Assert.Equal(
            ["Bearer", "Basic realm=\"SCIM\", charset=\"UTF-8\""],
            response
                .Headers
                .WwwAuthenticate
                .Select(challenge => challenge.ToString())
                .ToArray());
    }

    [Theory]
    [InlineData("POST", "/Bulk")]
    [InlineData("GET", "/Schemas")]
    [InlineData("GET", "/Unknown")]
    public async Task Send_OtherEndpointWithoutCredentialsWhileAChannelAcceptsBasic_NamesBasic(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(OktaBasicPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            authenticated: false);

        // Assert
        await AssertRefusedAsync(response, cancellationToken);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Basic");
    }

    [Fact]
    public async Task GetUsers_RefusedTokenWhileAChannelAcceptsBasic_NamesBasic()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            OktaBasicPolicy(_ => Without("exp")),
            cancellationToken);

        // Act
        using var response = await SendAsync(host, new AuthenticationHeaderValue("Bearer", "any"), cancellationToken);

        // Assert
        await AssertRefusedAsync(response, cancellationToken);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Basic");
    }

    [Fact]
    public async Task GetUsers_HostChallengeAlreadyNamesBasic_KeepsItAsTheOnlyBasicChallenge()
    {
        // Arrange
        const string challenge = "Digest realm=\"a, b\", basic realm=\"host\"";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            OktaBasicPolicy(challenge: challenge),
            cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal(
            ["Digest realm=\"a, b\"", "basic realm=\"host\""],
            response
                .Headers
                .WwwAuthenticate
                .Select(value => value.ToString())
                .ToArray());
    }

    [Fact]
    public async Task GetUsers_NoCredentialsWithoutAChannelThatAcceptsBasic_NamesOnlyTheHostScheme()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal(
            "Bearer",
            Assert.Single(response.Headers.WwwAuthenticate)
                .Scheme);
    }

    /// <summary>Declares an Okta channel whose callers may use HTTP Basic next to the ordinary channel.</summary>
    internal static ScimProviderTestPolicy OktaBasicPolicy(
        Func<string, Claim[]>? tokenClaims = null,
        string? challenge = null
    ) => new()
    {
        TokenClaims = tokenClaims,
        Challenge = challenge,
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

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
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
