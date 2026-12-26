using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using Doka.AspNetCore.Scim.Search;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Search budgets that two hosts on one database share: client searches and password candidates.</summary>
public abstract class ScimSharedSearchRateSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimSharedSearchRateSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SendAsync_SevenSearchesAcrossTwoHosts_AdmitsOnlyTheSharedClientBudget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RateLab.StartAsync(database, cancellationToken);

        // Act
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 7)
                .Select(index => lab.SearchAsync(index, cancellationToken))
                .ToArray());

        // Assert
        Assert.Equal(3, results.Count(result => result.Status == HttpStatusCode.OK));
        Assert.Equal(4, results.Count(result => result.Status == HttpStatusCode.TooManyRequests));
    }

    [Theory]
    [DatabaseLines]
    public async Task SendAsync_SearchBeyondTheSharedClientBudget_Returns429ThatMustNotBeStored(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RateLab.StartAsync(database, cancellationToken);
        for (var index = 0; index < 3; index++)
        {
            await lab.SearchAsync(index, cancellationToken);
        }

        // Act
        var limited = await lab.SearchAsync(3, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.Status);
        Assert.True(limited.NoStore);
        Assert.Equal(
            "429",
            limited
                .Body
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SendAsync_FourCandidateSearchesAcrossTwoHosts_AdmitsOnlyTheSharedCandidateBudget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RateLab.StartAsync(database, cancellationToken);

        // Act
        var candidates = await Task.WhenAll(
            Enumerable
                .Range(0, 4)
                .Select(index => lab.SearchCandidatesAsync(index, cancellationToken))
                .ToArray());

        // Assert
        Assert.Equal(2, candidates.Count(result => result.Status == HttpStatusCode.BadRequest));
        Assert.Equal(2, candidates.Count(result => result.Status == HttpStatusCode.TooManyRequests));
    }

    [Theory]
    [DatabaseLines]
    public async Task SendAsync_AdmittedCandidateSearchWithoutAComparer_Returns400InvalidFilter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RateLab.StartAsync(database, cancellationToken);

        // Act
        var admitted = await lab.SearchCandidatesAsync(0, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, admitted.Status);
        Assert.Equal(
            "invalidFilter",
            admitted
                .Body
                .GetProperty("scimType")
                .GetString());
    }

    private sealed record Outcome(
        HttpStatusCode Status,
        bool? NoStore,
        JsonElement Body
    );

    /// <summary>
    /// Two hosts on the same database with a client budget of three and a candidate budget of four; even calls go
    /// to the first host, odd calls to the second.
    /// </summary>
    private sealed class RateLab : IAsyncDisposable
    {
        private const string SearchRequest = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
        private readonly HttpClient[] _clients;
        private readonly WebApplication _first;

        private readonly ScimAdapterHost _host;
        private readonly WebApplication _second;

        private RateLab(
            ScimAdapterHost host,
            WebApplication first,
            WebApplication second
        )
        {
            _host = host;
            _first = first;
            _second = second;
            _clients =
            [
                new HttpClient
                {
                    Timeout = Timeout.InfiniteTimeSpan,
                    BaseAddress = new Uri(first.Urls.Single() + "/scim/"),
                },
                new HttpClient
                {
                    Timeout = Timeout.InfiniteTimeSpan,
                    BaseAddress = new Uri(second.Urls.Single() + "/scim/"),
                },
            ];
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var client in _clients)
            {
                client.Dispose();
            }

            await _second.StopAndDisposeAsync();
            await _first.StopAndDisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<RateLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

            return new RateLab(
                host,
                await OpenAsync(host, cancellationToken),
                await OpenAsync(host, cancellationToken));
        }

        /// <summary>Sends a POST search on even calls and a GET search on odd calls, alternating the hosts.</summary>
        internal async Task<Outcome> SearchAsync(
            int index,
            CancellationToken cancellationToken
        )
        {
            using var message = new Dictionary<bool, Func<HttpRequestMessage>>
            {
                [true] = () => new HttpRequestMessage(HttpMethod.Post, new Uri("Groups/.search", UriKind.Relative))
                {
                    Content = new StringContent(
                        $$"""{"schemas":["{{SearchRequest}}"],"count":0}""",
                        Encoding.UTF8,
                        "application/scim+json"),
                },
                [false] = () => new HttpRequestMessage(
                    HttpMethod.Get,
                    new Uri("Users?count=0&startIndex=1", UriKind.Relative)),
            }[index % 2 == 0]();

            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "fixture");

            return await SendAsync(_clients[index % 2], message, cancellationToken);
        }

        internal async Task<Outcome> SearchCandidatesAsync(
            int index,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("Users/.search", UriKind.Relative));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "candidate-fixture");
            request.Content = new StringContent(
                $$"""{"schemas":["{{SearchRequest}}"],"count":"""
                + """0,"filter":"password eq \"synthetic\" or password eq \"synthetic\""}""",
                Encoding.UTF8,
                "application/scim+json");

            return await SendAsync(_clients[index % 2], request, cancellationToken);
        }

        private static async Task<Outcome> SendAsync(
            HttpClient client,
            HttpRequestMessage message,
            CancellationToken cancellationToken
        )
        {
            using var response = await client.SendAsync(message, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            using var body = JsonDocument.Parse(
                text.Length == 0
                    ? "{}"
                    : text);

            return new Outcome(response.StatusCode, response.Headers.CacheControl?.NoStore, body.RootElement.Clone());
        }

        private static async Task<WebApplication> OpenAsync(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder
                .Services
                .AddAuthentication("test")
                .AddScheme<AuthenticationSchemeOptions, Authentication>("test", _ => { });

            builder.Services.AddSingleton<IScimProvisioningAccessResolver, Access>();
            builder.Services.AddScimTestChannels(
                new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]),
                "matrix");

            builder.Services.AddSingleton<TimeProvider>(new Clock());
            builder.Services.AddScimSearchRate(
                new ScimSearchRateOptions
                {
                    Installation = "native-http-test",
                    Client = new ScimSearchRateBudget(3, 1, TimeSpan.FromDays(1)),
                    CandidateAggregate = new ScimSearchRateBudget(4, 1, TimeSpan.FromDays(1)),
                    CanComparePassword = scope => scope.ActorId == "candidate-client",
                });

            builder.Services.AddDbContext<HostDb>(host.ConfigureFixture);
            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<HostDb>();

            var app = builder.Build();
            app.UseAuthentication();
            app
                .MapGroup("/scim")
                .MapScimIdentities(resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

            await app.StartAsync(cancellationToken);

            return app;
        }
    }

    private sealed class HostDb : DbContext
    {
        public HostDb(
            DbContextOptions<HostDb> options
        ) : base(options) { }
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope(
                    "matrix",
                    "source",
                    caller.Identity?.Name ?? throw new InvalidOperationException("The caller has no name.")),
                ScimSharedSearchRateValues.Access.Base,
                _ => true,
                (_, _) => true,
                (_, _) => true,
                new ScimSearchGrant(null, "stable")));
    }

    private sealed class Authentication : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public Authentication(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder
        ) : base(options, logger, encoder) { }

        /// <summary>Names the bearer scheme, which the provider requires of an anonymous caller's answer.</summary>
        protected override Task HandleChallengeAsync(
            AuthenticationProperties properties
        )
        {
            Response.Headers.WWWAuthenticate = "Bearer";
            return base.HandleChallengeAsync(properties);
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [
                    new Claim(
                        ClaimTypes.Name,
                        ScimSharedSearchRateValues.Authentication.Names[Request.Headers.Authorization.ToString()]),
                    .. ScimTestTokens.Valid(),
                ],
                Scheme.Name);

            return Task.FromResult(
                AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
