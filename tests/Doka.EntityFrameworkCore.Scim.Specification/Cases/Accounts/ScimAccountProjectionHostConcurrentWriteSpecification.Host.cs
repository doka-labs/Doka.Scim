using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostConcurrentWriteSpecification<TServer>
{
    /// <summary>
    /// Seeds a locally granted account and one "staff" group per source, starts an HTTP host whose account projection
    /// grants the reader right through either group, and creates the same user name through both sources.
    /// </summary>
    private async Task<ProjectionHost> StartProjectionHostAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken,
        bool createUsers = true
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var options = new DbContextOptionsBuilder<AccountsDb>();
        database.UseScim(options, "Ac_");
        var seed = new AccountsDb(options.Options);
        await seed.Database.EnsureCreatedAsync(cancellationToken);
        seed.Accounts.Add(new Account { LocalGrant = true });
        await seed.SaveChangesAsync(cancellationToken);
        var setup = new EfScimStore<AccountsDb>(seed, new ScimUserNamePreparation(), TimeProvider.System, []);
        var groups = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var source in new[] { "owner", "csv" })
        {
            var created = await setup.CreateGroupAsync(
                new ScimProvisioningScope(
                    source == "csv"
                        ? "partner"
                        : "tenant",
                    source,
                    source),
                new ScimGroupCreate("staff"),
                cancellationToken);

            groups[source] = created.Id;
        }

        var projection = new Host(
            new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v1")
                .Text("displayName", account => account.Name)
                .Compile());

        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        ScimChallengeAuthentication.Register(builder.Services);
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection();
        builder.Services.AddSingleton<IScimProvisioningAccessResolver, SourceAccess>();
        builder.Services.AddScimTestChannels(
            ScimResourceCatalog.Standard,
            caller => caller.Identity?.Name == "csv"
                ? "partner"
                : "tenant",
            "tenant",
            "partner");

        // WHY: The options callback runs only while the provider built from these services is alive, and the
        // fixture disposes that provider before the database.
        builder.Services.AddDbContext<AccountsDb>(context => database.UseScim(context, "Ac_"));
        builder
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<AccountsDb>();

        builder.Services.AddSingleton(projection);
        builder.Services.AddScimAccountProjection<AccountsDb, Host>(
            new ScimAccountPolicy(
                "tenant",
                "app",
                1,
                null,
                groups.Select(pair => new ScimGroupRight(
                    pair.Key,
                    pair.Value,
                    "group-reader",
                    "reader",
                    Tenant: pair.Key == "csv"
                        ? "partner"
                        : null)))
            {
                LinkedTenants = ["partner"],
            });

        var app = builder.Build();
        app.Use(async (http, next) =>
        {
            var source = http
                .Request
                .Headers["X-Test-Source"]
                .ToString();

            if (groups.ContainsKey(source))
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, source)], "fixture"));
            }

            await next();
        });

        app
            .MapGroup("/scim")
            .MapScimIdentities();

        await app.StartAsync(cancellationToken);
        var host = new ProjectionHost(database, seed, app, projection, groups);
        if (createUsers)
        {
            await host.CreateUsersAsync(cancellationToken);
        }

        return host;
    }

    private sealed record CapturedResponse(
        HttpStatusCode Status,
        string? MediaType,
        string? Tag,
        byte[] Body
    )
    {
        internal static async Task<CapturedResponse> ReadAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken
        ) => new(
            response.StatusCode,
            response.Content.Headers.ContentType?.MediaType,
            response.Headers.ETag?.ToString(),
            await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    private sealed record GroupRace(
        CapturedResponse Owner,
        CapturedResponse Csv,
        int InitialEvents
    )
    {
        internal string LoserSource => Owner.Status == HttpStatusCode.OK
            ? "csv"
            : "owner";

        internal string WinnerSource => LoserSource == "csv"
            ? "owner"
            : "csv";

        internal CapturedResponse Loser => LoserSource == "csv"
            ? Csv
            : Owner;

        internal CapturedResponse Winner => WinnerSource == "csv"
            ? Csv
            : Owner;
    }

    /// <summary>
    /// Database, seed context, HTTP host and client of one projection case, disposed in reverse order.
    /// </summary>
    private sealed partial class ProjectionHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ScimTestDatabase _database;
        private readonly Host _projection;
        private readonly AccountsDb _seed;

        internal ProjectionHost(
            ScimTestDatabase database,
            AccountsDb seed,
            WebApplication app,
            Host projection,
            Dictionary<string, string> groups
        )
        {
            _database = database;
            _seed = seed;
            _app = app;
            _projection = projection;
            Groups = groups;

            // WHY: The client serves this case only and ends with its one in-process server, so no pooled handler is
            // reused.
            // ReSharper disable once ShortLivedHttpClient
            Client = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(app.Urls.Single() + "/scim/"),
            };
        }

        private HttpClient Client { get; }

        /// <summary>Gets the engine family of the database of the case.</summary>
        internal string Engine => _database.Engine;

        internal Dictionary<string, string> Groups { get; }

        internal Dictionary<string, string> Users { get; } = new(StringComparer.Ordinal);

        internal Dictionary<string, string> Tags { get; } = new(StringComparer.Ordinal);

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAndDisposeAsync();
            await _seed.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string source,
            string path,
            CancellationToken cancellationToken
        ) => SendAsync(method, source, path, null, null, cancellationToken);

        private async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string source,
            string path,
            object? body,
            string? tag,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-Test-Source", source);
            if (tag is not null)
            {
                request.Headers.Add("If-Match", tag);
            }

            if (body is not null)
            {
                request.Content = new StringContent(
                    JsonSerializer.Serialize(body),
                    Encoding.UTF8,
                    "application/scim+json");
            }

            return await Client.SendAsync(request, cancellationToken);
        }

        internal async Task CreateUsersAsync(
            CancellationToken cancellationToken
        )
        {
            foreach (var (source, group) in Groups)
            {
                using var created = await SendAsync(
                    HttpMethod.Post,
                    source,
                    "Users",
                    new
                    {
                        schemas = new[] { ScimIdentitySchemas.User.Id },
                        userName = "person",
                    },
                    null,
                    cancellationToken);

                RequireOutcome(HttpStatusCode.Created, created.StatusCode);
                using var user = JsonDocument.Parse(await created.Content.ReadAsByteArrayAsync(cancellationToken));
                Users[source] = user
                        .RootElement
                        .GetProperty("id")
                        .GetString()
                    ?? throw new InvalidOperationException("The created user has no id.");

                using var initial = await SendAsync(HttpMethod.Get, source, "Groups/" + group, cancellationToken);
                RequireOutcome(HttpStatusCode.OK, initial.StatusCode);
                Tags[source] = initial.Headers.ETag?.ToString()
                    ?? throw new InvalidOperationException("The group has no version.");
            }
        }

        /// <summary>Makes both membership saves wait for each other and replaces both groups at once.</summary>
        internal async Task<GroupRace> RaceGroupReplacementsAsync(
            CancellationToken cancellationToken
        )
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var arrivals = new int[1];
            _projection.BeforeMembershipSave = async callbackCancellationToken =>
            {
                if (Interlocked.Increment(ref arrivals[0]) == 2)
                {
                    ready.TrySetResult();
                }

                await ready.Task.WaitAsync(callbackCancellationToken);
            };

            var initialEvents = await CountAccountEventsAsync(cancellationToken);
            var first = ReplaceGroupAsync("owner", cancellationToken);
            var second = ReplaceGroupAsync("csv", cancellationToken);

            var both = Task.WhenAll(first, second);
            using var observation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var blocked = ScimLockWait.BlockedOrDoneAsync(_seed, both, observation.Token);

            // WHY: The membership save of a group locks before the host projection runs. A replacement that waits
            // on those locks cannot reach the projection, and one that ended cannot either; the held one then
            // proceeds alone.
            await Task.WhenAny(ready.Task, blocked, Task.WhenAny(first, second));

            ready.TrySetResult();
            await EndObservationAsync(observation, blocked, cancellationToken);
            await both;
            using var owner = await first;
            using var csv = await second;

            return new GroupRace(
                await CapturedResponse.ReadAsync(owner, cancellationToken),
                await CapturedResponse.ReadAsync(csv, cancellationToken),
                initialEvents);
        }

        // WHY: The lock observation reads through the seed context, which the test reads and disposes after the
        // race. Ending only the observation's own cancellation keeps a real failure of the observation visible.
        private static async Task EndObservationAsync(
            CancellationTokenSource observation,
            Task blocked,
            CancellationToken cancellationToken
        )
        {
            await observation.CancelAsync();
            try
            {
                await blocked;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The observation ended because the race no longer needs it.
            }
        }

        internal async Task<CapturedResponse> RetryLoserAsync(
            GroupRace race,
            CancellationToken cancellationToken
        )
        {
            _projection.BeforeMembershipSave = null;
            using var retried = await ReplaceGroupAsync(race.LoserSource, cancellationToken);

            return await CapturedResponse.ReadAsync(retried, cancellationToken);
        }

        internal Task<HttpResponseMessage> RemoveMemberAsync(
            string source,
            CancellationToken cancellationToken
        ) => SendAsync(
            HttpMethod.Patch,
            source,
            "Groups/" + Groups[source],
            new
            {
                schemas = ScimAccountProjectionHostConcurrentWriteValues.PatchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "remove",
                        path = "members[value eq " + JsonSerializer.Serialize(Users[source]) + "]",
                    },
                },
            },
            null,
            cancellationToken);

        internal async Task<bool> HasMembersAsync(
            string source,
            CancellationToken cancellationToken
        )
        {
            using var group = await SendAsync(HttpMethod.Get, source, "Groups/" + Groups[source], cancellationToken);
            group.EnsureSuccessStatusCode();
            using var snapshot = JsonDocument.Parse(await group.Content.ReadAsByteArrayAsync(cancellationToken));

            return snapshot.RootElement.TryGetProperty("members", out var members) && members.GetArrayLength() > 0;
        }

        internal Task<int> CountAccountEventsAsync(
            CancellationToken cancellationToken
        ) => _seed
            .Set<ScimAccountEvent>()
            .CountAsync(cancellationToken);

        internal Task<List<string>> ReadRightGroupsAsync(
            CancellationToken cancellationToken
        ) => _seed
            .Set<ScimAccountRight>()
            .Select(row => EF.Property<string>(row, "GroupId"))
            .ToListAsync(cancellationToken);

        internal Task<Account> ReadAccountAsync(
            CancellationToken cancellationToken
        ) => _seed
            .Accounts
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        private Task<HttpResponseMessage> ReplaceGroupAsync(
            string source,
            CancellationToken cancellationToken
        ) => SendAsync(
            HttpMethod.Put,
            source,
            "Groups/" + Groups[source],
            new
            {
                schemas = new[] { ScimIdentitySchemas.Group.Id },
                displayName = "staff",
                members = new[] { new { value = Users[source] } },
            },
            Tags[source],
            cancellationToken);
    }
}
