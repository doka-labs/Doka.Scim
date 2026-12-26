using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Net.Http.Headers;
using SameSiteMode = Microsoft.AspNetCore.Http.SameSiteMode;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimProxyTransportTests
{
    [Fact]
    public async Task GetSchemas_NoSession_Returns401()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SessionHost.StartAsync(cancellationToken);

        // Act
        using var before = await host.Client.GetAsync(SessionHost.Schemas, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, before.StatusCode);
    }

    [Fact]
    public async Task PostSession_NoClientCertificate_Returns401WithoutACookie()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SessionHost.StartAsync(cancellationToken);

        // Act
        using var refused = await host.Anonymous.PostAsync(SessionHost.Session, null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.False(refused.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task PostSession_AccountCertificate_IssuesASecureHttpOnlySessionCookie()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SessionHost.StartAsync(cancellationToken);

        // Act
        using var login = await host.Client.PostAsync(SessionHost.Session, null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var cookie = SetCookieHeaderValue.Parse(Assert.Single(login.Headers.GetValues("Set-Cookie")));
        Assert.True(cookie is { Secure: true, HttpOnly: true });
        Assert.Null(cookie.Expires);
        Assert.Null(cookie.MaxAge);
    }

    [Fact]
    public async Task PostSession_SecondLogin_IssuesANewTicketUnderTheSameCookieName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SessionHost.StartAsync(cancellationToken);
        using var login = await host.Client.PostAsync(SessionHost.Session, null, cancellationToken);
        var cookie = SetCookieHeaderValue.Parse(
            login
                .Headers
                .GetValues("Set-Cookie")
                .Single());

        // Act
        using var nextLogin = await host.Client.PostAsync(SessionHost.Session, null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, nextLogin.StatusCode);
        var nextCookie = SetCookieHeaderValue.Parse(Assert.Single(nextLogin.Headers.GetValues("Set-Cookie")));
        Assert.True(cookie.Name.Equals(nextCookie.Name));
        Assert.False(cookie.Value.Equals(nextCookie.Value));
    }

    [Fact]
    public async Task GetSchemas_ValidSession_ReturnsOnlyTheGrantedSchemaFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SessionHost.StartAsync(cancellationToken);
        using var login = await host.Client.PostAsync(SessionHost.Session, null, cancellationToken);

        // Act
        using var permitted = await host.Client.GetAsync(SessionHost.Schemas, cancellationToken);
        using var body = JsonDocument.Parse(await permitted.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, permitted.StatusCode);
        var schema = Assert.Single(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            ScimIdentitySchemas.User.Id,
            schema
                .GetProperty("id")
                .GetString());

        var fields = schema
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(field => field
                .GetProperty("name")
                .GetString())
            .ToArray();

        Assert.Contains("userName", fields);
        Assert.DoesNotContain("displayName", fields);
    }

    [Fact]
    public async Task GetSchemas_SessionTicketExpired_Returns401WithoutRenewingTheCookie()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SessionHost.StartAsync(cancellationToken);
        using var login = await host.Client.PostAsync(SessionHost.Session, null, cancellationToken);
        host.Clock.Advance(TimeSpan.FromMinutes(11));

        // Act
        using var expired = await host.Client.GetAsync(SessionHost.Schemas, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        Assert.False(expired.Headers.Contains("Set-Cookie"));
    }

    private sealed class SessionHost : IAsyncDisposable
    {
        private readonly X509Certificate2 _account;
        private readonly WebApplication _app;
        private readonly X509Certificate2 _server;

        private SessionHost(
            X509Certificate2 server,
            X509Certificate2 account,
            SessionClock clock,
            WebApplication app
        )
        {
            _server = server;
            _account = account;
            _app = app;
            Clock = clock;
            Client = CreateTlsClient(server, account);
            Client.BaseAddress = new Uri(app.Urls.Single());
            Anonymous = CreateTlsClient(server);
            Anonymous.BaseAddress = Client.BaseAddress;
        }

        internal static Uri Schemas { get; } = new("/scim/Schemas", UriKind.Relative);
        internal static Uri Session { get; } = new("/session", UriKind.Relative);
        internal SessionClock Clock { get; }
        internal HttpClient Client { get; }
        internal HttpClient Anonymous { get; }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            Anonymous.Dispose();
            await _app.StopAndDisposeAsync();
            _account.Dispose();
            _server.Dispose();
        }

        internal static async Task<SessionHost> StartAsync(
            CancellationToken cancellationToken
        )
        {
            var server = Certificate();
            var account = Certificate();
            var accountData = account.RawData;
            var clock = new SessionClock();
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.WebHost.UseKestrel(options => options.Listen(
                IPAddress.Loopback,
                0,
                listen => listen.UseHttps(https =>
                {
                    https.ServerCertificate = server;
                    https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                    https.ClientCertificateValidation = (peer, _, _) => Same(peer, accountData);
                })));

            builder
                .Services
                .AddAuthentication("session")
                .AddCookie(
                    "session",
                    options =>
                    {
                        options.TimeProvider = clock;
                        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
                        options.SlidingExpiration = false;
                        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                        options.Cookie.SameSite = SameSiteMode.Strict;
                        options.Events.OnRedirectToLogin = context =>
                        {
                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                            context.Response.Headers.WWWAuthenticate = "Session";
                            return Task.CompletedTask;
                        };
                    });

            builder.Services.AddSingleton<IScimDiscoveryAccessResolver, CertificateGrants>();
            builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
            var app = builder.Build();
            app.UseScimTransportSecurity();
            app.UseAuthentication();
            app.MapPost(
                "/session",
                async (HttpContext http) =>
                {
                    if (!Same(await http.Connection.GetClientCertificateAsync(http.RequestAborted), accountData))
                    {
                        return Results.Unauthorized();
                    }

                    await http.SignInAsync(
                        "session",
                        new ClaimsPrincipal(
                            new ClaimsIdentity([new Claim(ClaimTypes.Name, "accounts")], "host-certificate")));

                    return Results.NoContent();
                });

            app
                .MapGroup("/scim")
                .MapScimSchemas();

            await app.StartAsync(cancellationToken);

            return new SessionHost(server, account, clock, app);
        }
    }

    /// <summary>A clock that starts at a fixed instant and moves only when the case advances it.</summary>
    private sealed class SessionClock : TimeProvider
    {
        private long _ticks = new DateTimeOffset(
            2026,
            1,
            2,
            3,
            4,
            5,
            TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public void Advance(
            TimeSpan interval
        ) => Interlocked.Add(ref _ticks, interval.Ticks);
    }
}
