using System.IO;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Scenarios;

internal sealed class ScimRegionalPeer : IAsyncDisposable, IScimPublicationSubscriptions,
    IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver, IScimSetFeedAuthority
{
    internal const string Enterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private readonly WebApplication _app;
    private readonly X509Certificate2 _certificate;
    private readonly Dictionary<string, HttpClient> _clients = new(StringComparer.Ordinal);

    private readonly string _db = Path.Combine(
        Path.GetTempPath(),
        Guid
            .NewGuid()
            .ToString("N")
        + ".db");

    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _tls = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Dictionary<string, string> _tokens = new(StringComparer.Ordinal);
    internal volatile bool PermitDepartment;
    internal volatile bool PermitNotice = true;

    internal volatile bool PermitTransfer = true;
    internal volatile string? SelectedSubject;

    internal ScimRegionalPeer()
    {
        foreach (var actor in new[] { "owner", "region-a", "region-b" })
        {
            _tokens.Add(actor, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        }

        var cert = new CertificateRequest("CN=localhost", _tls, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        cert.CertificateExtensions.Add(names.Build());

        // WHY: The platform validates the certificate against the system clock, and it may refuse a certificate with a
        // validity far longer than the run, so the window is placed around now.
        _certificate = cert.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var host = WebApplication.CreateBuilder();
        host.Services.AddScimTestBudget();
        host.Services.AddScimTestChallenge();
        host.Logging.ClearProviders();
        host.WebHost.UseKestrel(options => options.Listen(
            IPAddress.Loopback,
            0,
            listen => listen.UseHttps(_certificate)));

        host.Services.AddDbContext<Host>(options => options
            .UseSqlite("Data Source=" + _db + ";Pooling=False;Default Timeout=0", provider => provider.UseScim())
            .UseScimStore());

        host
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<Host>();

        host.Services.AddSingleton<IScimProvisioningAccessResolver>(this);
        host.Services.AddSingleton<IScimDiscoveryAccessResolver>(this);
        var catalog = new ScimResourceCatalog([ScimIdentityResourceTypes.User]);
        host.Services.AddScimTestChannels(catalog, "tenant");
        host.Services.AddScimChannels(catalog, channels => channels.AddFeed("subscriptions", "tenant"));
        host.Services.AddSingleton<IScimSetFeedAuthority>(this);
        host.Services.AddSingleton<IScimPublicationSubscriptions>(this);
        host.Services.AddScimProvider();
        _app = host.Build();
        _app.Use(async (http, next) =>
        {
            var token = http.Request.Headers.Authorization.ToString();
            var actor = _tokens.FirstOrDefault(pair => "Bearer " + pair.Value == token)
                .Key;

            if (actor is null)
            {
                http.Response.StatusCode = 401;
                return;
            }

            http.User = new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.Name, actor), .. ScimTestTokens.Valid()], "fixture"));

            await next();
        });

        _app.MapScimIdentities(resourceTypes: [ScimIdentityResourceTypes.User]);
        _app.MapScimDiscovery();
        _app.MapScimSetDelivery();
        foreach (var actor in _tokens)
        {
            var client = new HttpClient(
                new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    ServerCertificateCustomValidationCallback = (_, peer, _, errors) => peer is not null
                        && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0
                        && peer
                            .RawData
                            .AsSpan()
                            .SequenceEqual(_certificate.RawData),
                }) { Timeout = Timeout.InfiniteTimeSpan };

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", actor.Value);
            _clients.Add(actor.Key, client);
        }
    }

    internal Uri Address
    {
        get => field ?? throw new InvalidOperationException("Address is read before the scenario sets it.");
        private set;
    }

    internal SecurityKey VerificationKey => new ECDsaSecurityKey(_signer);

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        await _app.StopAndDisposeAsync();
        _certificate.Dispose();
        _tls.Dispose();
        _signer.Dispose();
        File.Delete(_db);
    }

    public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimDiscoveryEndpoint endpoint,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult(
        Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
            .Name
        == "owner"
            ? new ScimDiscoveryAccess(
                "tenant",
                "source",
                Address,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.User])
            : null);

    public ValueTask<ScimProvisioningAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimResourceTypeDefinition resourceType,
        ScimProvisioningOperation operation,
        string? resourceId,
        CancellationToken cancellationToken
    )
    {
        var actor = Assert.IsType<string>(
            Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
                .Name,
            exactMatch: false);

        var owner = actor == "owner";
        if (!owner
            && (actor != "region-a"
                || !PermitTransfer
                || operation != ScimProvisioningOperation.Read
                || (SelectedSubject is not null && SelectedSubject != resourceId)))
        {
            return ValueTask.FromResult<ScimProvisioningAccess?>(null);
        }

        return ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope("tenant", "source", actor),
                Address,
                schema => owner || schema != Enterprise || PermitDepartment,
                (schema, path) => owner || MayRead(schema, path),
                (_, _) => owner));
    }

    public Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
        ScimPublicationChange change,
        CancellationToken cancellationToken
    ) => Task.FromResult<IReadOnlyList<ScimPublicationTarget>>(
        PermitNotice && change.Scope is { TenantId: "tenant", SourceId: "source" }
            ?
            [
                new ScimPublicationTarget(
                    Grant(),
                    "agreement",
                    _ => false,
                    (_, _) => false,
                    path => path is "userName" or "displayName"),
            ]
            : []);

    public Task<ScimSetFeedGrant?> ResolveAsync(
        ClaimsPrincipal caller,
        string feedId,
        ScimSetFeedOperation operation,
        CancellationToken cancellationToken
    ) => Task.FromResult(
        Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
            .Name
        == "region-a"
        && feedId == "subscriptions"
        && operation == ScimSetFeedOperation.Poll
            ? Grant()
            : null);

    internal async Task StartAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = _app.Services.CreateAsyncScope();
        await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        await _app.StartAsync(cancellationToken);
        Address = new Uri(_app.Urls.Single());
        foreach (var client in _clients.Values)
        {
            client.BaseAddress = Address;
        }
    }

    internal async Task<int> StoredUsersAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = _app.Services.CreateAsyncScope();

        return await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimUser>()
            .CountAsync(cancellationToken);
    }

    internal async Task<HttpResponseMessage> SendAsync(
        string actor,
        HttpMethod method,
        string path,
        JsonNode? body,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Add("X-Transfer-Region", "region-a");
        if (body is not null)
        {
            request.Content = new StringContent(
                body.ToJsonString(),
                Encoding.UTF8,
                path.StartsWith("Events/", StringComparison.Ordinal)
                    ? "application/json"
                    : "application/scim+json");
        }

        return await _clients[actor]
            .SendAsync(request, cancellationToken);
    }

    internal Task<HttpResponseMessage> GetAsync(
        string actor,
        string path,
        CancellationToken cancellationToken
    ) => SendAsync(actor, HttpMethod.Get, path, null, cancellationToken);

    private bool MayRead(
        string schema,
        string path
    ) => schema == Enterprise
        ? path == "department" && PermitDepartment
        : path is "schemas"
            or "id"
            or "meta"
            or "meta.resourceType"
            or "meta.location"
            or "userName"
            or "displayName"
            or "name"
            or "name.givenName"
            or "emails"
            or "emails.type"
            or "emails.value";

    private ScimSetFeedGrant Grant() => new(
        new ScimSetFeed(
            new ScimProvisioningScope("tenant", "source", "publisher"),
            "subscriptions",
            "generation",
            "publisher",
            "region-a",
            "region-a"),
        VerificationKey,
        PublisherCredentials: new SigningCredentials(VerificationKey, SecurityAlgorithms.EcdsaSha256));

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }
}
