using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>A feed whose agreement refuses a write that it could not describe, as the writer sees it.</summary>
public sealed class ScimStrictPublicationTests
{
    private const string Change = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"title","value":"Manager"}]}
        """;

    [Fact]
    public async Task PatchUser_ChangeTheStrictFeedCannotReceive_Returns409AndKeepsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subscription = new Subscription();
        await using var host = await StartAsync(subscription, cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("ann", cancellationToken)).Id();
        using var before = await host.SendAsync(HttpMethod.Get, path, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Patch, path, cancellationToken, Change);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.ToString());
        ScimTestExchange.AssertError(error, "409", null, "The required event representation is unavailable.");
        using var after = await host.SendAsync(HttpMethod.Get, path, cancellationToken);
        Assert.NotNull(before.Headers.ETag);
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
        Assert.False((await after.ReadJsonAsync(cancellationToken)).TryGetProperty("title", out _));
    }

    // WHY: Only the agreement of the host decides. A client cannot ask for an exception to it.
    [Theory]
    [InlineData("Prefer", "handling=lenient")]
    [InlineData("Prefer", "return=minimal")]
    public async Task PatchUser_ClientStatesAPreferenceAgainstTheStrictFeed_StillReturns409(
        string name,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subscription = new Subscription();
        await using var host = await StartAsync(subscription, cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("ann", cancellationToken)).Id();
        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.Add(name, value);
        request.Content = new StringContent(Change, Encoding.UTF8, "application/scim+json");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PatchUser_StrictAgreementEndedByTheHost_CommitsTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subscription = new Subscription();
        await using var host = await StartAsync(subscription, cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("ann", cancellationToken)).Id();
        using var refused = await host.SendAsync(HttpMethod.Patch, path, cancellationToken, Change);
        subscription.Strict = false;

        // Act
        using var response = await host.SendAsync(HttpMethod.Patch, path, cancellationToken, Change);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<ScimProviderTestHost> StartAsync(
        Subscription subscription,
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            ConfigureServices = services => services
                .AddScimChannels(
                    ScimResourceCatalog.Standard,
                    channels => channels.AddFeed("strict", ScimProviderTestPolicy.TenantId))
                .AddSingleton<IScimPublicationSubscriptions>(subscription)
                .AddSingleton<IScimSetFeedAuthority>(subscription),
        },
        cancellationToken);

    /// <summary>One Full-only feed that must not learn the title of a user.</summary>
    private sealed class Subscription : IScimPublicationSubscriptions, IScimSetFeedAuthority, IDisposable
    {
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        internal bool Strict { get; set; } = true;

        public void Dispose() => _signer.Dispose();

        public Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
            ScimPublicationChange change,
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<ScimPublicationTarget>>(
        [
            new ScimPublicationTarget(
                Grant(),
                "strict-1",
                _ => true,
                (_, path) => path != "title",
                _ => true,
                ScimPublicationMode.Full,
                Strict),
        ]);

        public Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimSetFeedGrant?>(Grant());

        private ScimSetFeedGrant Grant()
        {
            var key = new ECDsaSecurityKey(_signer);

            return new ScimSetFeedGrant(
                new ScimSetFeed(
                    new ScimProvisioningScope(
                        ScimProviderTestPolicy.TenantId,
                        ScimProviderTestPolicy.SourceId,
                        "publisher"),
                    "strict",
                    "one",
                    "issuer",
                    "audience",
                    "receiver"),
                key,
                PublisherCredentials: new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));
        }
    }
}
