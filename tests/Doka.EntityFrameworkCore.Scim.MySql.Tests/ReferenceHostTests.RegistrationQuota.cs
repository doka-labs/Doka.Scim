using System.Net.Security;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const string Activate = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"active","value":true}]}
        """;

    private const string PendingRegistration =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"quota-pending","active":false}""";

    private static readonly string[] s_registrationRoutes = ["east", "west"];
    private static readonly TimeSpan s_quotaWindow = TimeSpan.FromHours(1);

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task Register_FirstRequestOfARoute_Returns201(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await using var front = await RegistrationFront.StartAsync(host);

        // Act
        using var response = await front.RegisterAsync("east", "quota-first");

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task Register_SecondRequestOfTheSameRoute_Returns429WithARetryAfterWithinTheWindow(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await using var front = await RegistrationFront.StartAsync(host);
        await front.ArrangeRegisteredAsync("east", "quota-first");

        // Act
        using var response = await front.RegisterAsync("east", "quota-second");

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var retry = Assert.IsType<TimeSpan>(response.Headers.RetryAfter?.Delta);
        Assert.InRange(retry, TimeSpan.FromSeconds(1), s_quotaWindow);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task Register_RefusedRequest_WritesNoJournalEntry(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await using var front = await RegistrationFront.StartAsync(host);
        var initial = await front.CountServiceJournalAsync();
        await front.ArrangeRegisteredAsync("east", "quota-first");

        // Act
        using var response = await front.RegisterAsync("east", "quota-second");

        // Assert
        Assert.Equal(initial + 1, await front.CountServiceJournalAsync());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task Register_AnotherRouteAfterTheFirstIsExhausted_CreatesAnInactiveUserInItsTenant(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await using var front = await RegistrationFront.StartAsync(host);
        await front.ArrangeRegisteredAsync("east", "quota-first");
        using var refused = await front.RegisterAsync("east", "quota-second");

        // Act
        using var response = await front.RegisterAsync("west", "quota-first");

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var accepted = await front.ReadQuotaUsersAsync();
        Assert.Equal(
            [("tenant-a", "quota-first", false), ("tenant-b", "quota-first", (bool?)false)],
            accepted
                .Select(user => (user.TenantId, user.UserName, user.Active))
                .OrderBy(user => user.TenantId, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task Register_RefusedRequestRetriedAfterTheWindow_CreatesTheInactiveUserWithOneJournalEntry(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        await using var front = await RegistrationFront.StartAsync(host);
        var initial = await front.CountServiceJournalAsync();
        await front.ArrangeRegisteredAsync("east", "quota-first");
        using var refused = await front.RegisterAsync("east", "quota-second");
        if (refused.StatusCode != HttpStatusCode.TooManyRequests)
        {
            throw new InvalidOperationException("The second registration was not refused.");
        }

        // Act
        await front.RegisterAfterTheWindowAsync("east", "quota-second");

        // Assert
        var second = Assert.Single(await front.ReadQuotaUsersAsync(), user => user.UserName == "quota-second");
        Assert.Equal(("tenant-a", (bool?)false), (second.TenantId, second.Active));
        Assert.Equal(initial + 2, await front.CountServiceJournalAsync());
        Assert.Equal(
            1,
            await host.ReadStoreAsync(db => db
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.ResourceId == second.Id, TestCancellationToken)));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PatchUser_RegistrationServiceActivatingItsSubmission_Returns403AndKeepsItInactive(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var pending = await host.CreateAsync("Users", "registration-service", PendingRegistration);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "Users/" + pending,
            "registration-service",
            Activate,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var (active, actors) = await ReadRegistrationStateAsync(host, pending);
        Assert.False(active);
        Assert.Equal(["registration-service"], actors);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PatchUser_RegistrationVerifierActivatingTheSubmission_ActivatesItWithItsOwnJournalEntry(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var pending = await host.CreateAsync("Users", "registration-service", PendingRegistration);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "Users/" + pending,
            "registration-verifier",
            Activate,
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (active, actors) = await ReadRegistrationStateAsync(host, pending);
        Assert.True(active);
        Assert.Equal(["registration-service", "registration-verifier"], actors);
    }

    /// <summary>Reads whether the registered user is active and which actors journaled it, in revision order.</summary>
    private static Task<(bool? Active, string[] Actors)> ReadRegistrationStateAsync(
        ReferenceHost host,
        string id
    ) => host.ReadStoreAsync(async db =>
    {
        var active = await (from resource in db.Set<ScimResourceRecord>()
            join user in db.Set<ScimUser>() on resource.StorageKey equals user.StorageKey
            where resource.TenantId == "tenant-a" && resource.SourceId == "registration" && resource.Id == id
            select user.Active).SingleAsync(TestCancellationToken);

        var actors = await db
            .Set<ScimJournalEntry>()
            .Where(entry => entry.TenantId == "tenant-a" && entry.SourceId == "registration" && entry.ResourceId == id)
            .OrderBy(entry => entry.Revision)
            .Select(entry => entry.ActorId)
            .ToArrayAsync(TestCancellationToken);

        return (active, actors);
    });

    /// <summary>
    /// A rate-limited registration front over HTTPS that forwards each registration as an inactive user to the
    /// reference host; each route allows one registration per five seconds.
    /// </summary>
    private sealed class RegistrationFront : IAsyncDisposable
    {
        private readonly WebApplication _front;
        private readonly HttpClientHandler _handler;
        private readonly ReferenceHost _host;
        private readonly Dictionary<string, QuotaWindow> _limiters;

        private RegistrationFront(
            ReferenceHost host,
            WebApplication front,
            Dictionary<string, QuotaWindow> limiters
        )
        {
            _host = host;
            _front = front;
            _limiters = limiters;
            _handler = new HttpClientHandler();
            _handler.ServerCertificateCustomValidationCallback = (_, peer, _, errors) => peer is not null
                && peer.RawDataMemory.Span.SequenceEqual(host.Certificate.RawDataMemory.Span)
                && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None;

            // WHY: The client serves this front only and ends with its one in-process server, so no pooled handler
            // is reused.
            // ReSharper disable once ShortLivedHttpClient
            Browser = new HttpClient(_handler)
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(front.Urls.Single()),
            };
        }

        private HttpClient Browser { get; }

        public async ValueTask DisposeAsync()
        {
            Browser.Dispose();
            _handler.Dispose();
            await _front.StopAndDisposeAsync();
            foreach (var limiter in _limiters.Values)
            {
                await limiter.DisposeAsync();
            }
        }

        internal static async Task<RegistrationFront> StartAsync(
            ReferenceHost host
        )
        {
            var limiters = s_registrationRoutes.ToDictionary(
                route => route,
                _ => new QuotaWindow(),
                StringComparer.Ordinal);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(options => options.Listen(
                IPAddress.Loopback,
                0,
                listen => listen.UseHttps(host.Certificate)));

            builder.Services.AddRateLimiter(options =>
            {
                options.OnRejected = (context, _) =>
                {
                    context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var remaining))
                    {
                        context.HttpContext.Response.Headers.RetryAfter = Math
                            .Ceiling(remaining.TotalSeconds)
                            .ToString(CultureInfo.InvariantCulture);
                    }

                    return ValueTask.CompletedTask;
                };

                foreach (var route in s_registrationRoutes)
                {
                    options.AddPolicy(route, _ => RateLimitPartition.Get(route, key => limiters[key]));
                }
            });

            var front = builder.Build();
            front.UseRouting();
            front.UseRateLimiter();
            MapRegistration(front, host, "east", "registration-service");
            MapRegistration(front, host, "west", "west-registration");
            await front.StartAsync(TestCancellationToken);

            return new RegistrationFront(host, front, limiters);
        }

        internal async Task<HttpResponseMessage> RegisterAsync(
            string route,
            string name
        )
        {
            using var body = new StringContent(
                JsonSerializer.Serialize(new Registration(name)),
                Encoding.UTF8,
                "application/json");

            return await Browser.PostAsync(new Uri("/" + route, UriKind.Relative), body, TestCancellationToken);
        }

        internal async Task ArrangeRegisteredAsync(
            string route,
            string name
        )
        {
            using var response = await RegisterAsync(route, name);
            response.EnsureSuccessStatusCode();
        }

        /// <summary>Ends the quota window of the route and registers the name again.</summary>
        internal async Task RegisterAfterTheWindowAsync(
            string route,
            string name
        )
        {
            _limiters[route]
                .End();

            using var response = await RegisterAsync(route, name);
            response.EnsureSuccessStatusCode();
        }

        internal Task<int> CountServiceJournalAsync() => _host.ReadStoreAsync(db => db
            .Set<ScimJournalEntry>()
            .CountAsync(
                row => row.SourceId == "registration" && row.ActorId == "registration-service",
                TestCancellationToken));

        internal Task<QuotaUser[]> ReadQuotaUsersAsync() => _host.ReadStoreAsync(db
            => (from resource in db.Set<ScimResourceRecord>()
                join user in db.Set<ScimUser>() on resource.StorageKey equals user.StorageKey
                where resource.SourceId == "registration" && user.UserName.StartsWith("quota-")
                select new QuotaUser(resource.TenantId, resource.Id, user.UserName, user.Active))
            .ToArrayAsync(TestCancellationToken));

        private static void MapRegistration(
            WebApplication front,
            ReferenceHost host,
            string route,
            string serviceSubject
        ) => front
            .MapPost(
                "/" + route,
                async (Registration registration, CancellationToken cancellationToken) =>
                {
                    var payload = JsonSerializer.Serialize(
                        new
                        {
                            schemas = new[] { ScimIdentitySchemas.User.Id },
                            userName = registration.UserName,
                            active = false,
                        });

                    using var result = await host.SendAsync(
                        HttpMethod.Post,
                        "Users",
                        serviceSubject,
                        payload,
                        cancellationToken);

                    return Results.StatusCode((int)result.StatusCode);
                })
            .RequireRateLimiting(route);
    }

    private sealed record Registration(string UserName);

    /// <summary>The tenant, id, user name and active state of one registered user.</summary>
    private sealed record QuotaUser(
        string TenantId,
        string Id,
        string UserName,
        bool? Active
    );

    // WHY: The framework's window limiters replenish on their own clock as soon as the window has passed, which a test
    // cannot control. This limiter grants one permit per window and starts the next window only when a case ends it.
    private sealed class QuotaWindow : RateLimiter
    {
        private readonly Lock _gate = new();
        private bool _available = true;

        public override TimeSpan? IdleDuration => null;

        internal void End()
        {
            lock (_gate)
            {
                _available = true;
            }
        }

        public override RateLimiterStatistics GetStatistics()
        {
            lock (_gate)
            {
                return new RateLimiterStatistics
                {
                    CurrentAvailablePermits = _available
                        ? 1
                        : 0,
                };
            }
        }

        protected override RateLimitLease AttemptAcquireCore(
            int permitCount
        )
        {
            lock (_gate)
            {
                var granted = _available && permitCount <= 1;
                if (granted && permitCount == 1)
                {
                    _available = false;
                }

                return new Lease(granted);
            }
        }

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(
            int permitCount,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(AttemptAcquireCore(permitCount));
    }

    private sealed class Lease : RateLimitLease
    {
        private readonly bool _acquired;

        public Lease(
            bool acquired
        )
        {
            _acquired = acquired;
        }

        public override bool IsAcquired => _acquired;

        public override IEnumerable<string> MetadataNames => _acquired
            ? []
            : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(
            string metadataName,
            out object? metadata
        )
        {
            metadata = !_acquired && metadataName == MetadataName.RetryAfter.Name
                ? s_quotaWindow
                : null;

            return metadata is not null;
        }
    }
}
