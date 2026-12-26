using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimLiveCursorSpecification<TServer>
{
    /// <summary>The outcome of one HTTP call to the cursor host.</summary>
    private sealed record Reply(
        HttpStatusCode Status,
        JsonElement Body,
        EntityTagHeaderValue? ETag
    );

    /// <summary>
    /// An HTTP host on the adapter database whose reads can carry a write interceptor and whose patches signal the
    /// start of their transaction. Every caller is the same fixture client that may not read nick names.
    /// </summary>
    private sealed class CursorHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;
        private readonly ScimAdapterHost _host;
        private readonly bool _ownsHost;
        private readonly CancellationTokenSource _timeout;

        private CursorHost(
            ScimAdapterHost host,
            bool ownsHost,
            WebApplication app,
            CancellationTokenSource timeout
        )
        {
            _host = host;
            _ownsHost = ownsHost;
            _app = app;
            _timeout = timeout;
            _client = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(app.Urls.Single() + "/scim/"),
            };
        }

        internal ScimWriteTransactionStart Started { get; } = new() { Armed = true };

        internal ScimWriteAfterCount? Observer { get; set; }

        internal IServiceProvider Services => _app.Services;

        internal ScimMaterializationCounter Fields => _host.ReturnedFields;

        internal CancellationToken Token => _timeout.Token;

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAndDisposeAsync();
            _timeout.Dispose();
            if (_ownsHost)
            {
                await _host.DisposeAsync();
            }
        }

        internal static async Task<CursorHost> StartAsync(
            ScimTestDatabase database,
            string source,
            CancellationToken cancellationToken
        ) => await StartAsync(
            await ScimAdapterHost.StartAsync(database, cancellationToken),
            true,
            source,
            new CursorSettings(),
            cancellationToken);

        internal static async Task<CursorHost> StartAsync(
            ScimTestDatabase database,
            string source,
            CursorSettings settings,
            CancellationToken cancellationToken
        ) => await StartAsync(
            await ScimAdapterHost.StartAsync(database, cancellationToken),
            true,
            source,
            settings,
            cancellationToken);

        /// <summary>Starts a further instance with its own services on the database of this host.</summary>
        internal Task<CursorHost> StartInstanceAsync(
            string source,
            CursorSettings settings,
            CancellationToken cancellationToken
        ) => StartAsync(_host, false, source, settings, cancellationToken);

        private static async Task<CursorHost> StartAsync(
            ScimAdapterHost host,
            bool ownsHost,
            string source,
            CursorSettings settings,
            CancellationToken cancellationToken
        )
        {
            var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            CursorHost? cursor = null;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            ScimChallengeAuthentication.Register(builder.Services);
            builder.Logging.ClearProviders();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Services.AddHttpContextAccessor();
            builder.Services.AddSingleton(settings.Keys);
            builder.Services.AddSingleton<IScimProvisioningAccessResolver>(new Access(source, settings));
            builder.Services.AddScimTestChannels(
                new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]),
                "live-http");

            builder.Services.AddDbContext<CursorContext>((services, options) =>
            {
                host.ConfigureFixture(options);
                var method = services.GetRequiredService<IHttpContextAccessor>()
                    .HttpContext?.Request.Method;

                // WHY: The host assigns cursor after the callback is registered, and the callback has to see that
                // value.
                // ReSharper disable once AccessToModifiedClosure
                cursor?.Intercept(method, options);
            });

            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<CursorContext>();

            var app = builder.Build();
            app.Use(async (http, next) =>
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "fixture"));

                await next();
            });

            app
                .MapGroup("/scim")
                .MapScimIdentities(resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

            await app.StartAsync(timeout.Token);
            cursor = new CursorHost(host, ownsHost, app, timeout);

            return cursor;
        }

        internal async Task<Reply> CallAsync(
            HttpMethod method,
            string path,
            object? body = null
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
            if (body is not null)
            {
                request.Content = new StringContent(
                    JsonSerializer.Serialize(body),
                    Encoding.UTF8,
                    "application/scim+json");
            }

            using var response = await _client.SendAsync(request, Token);
            var bytes = await response.Content.ReadAsByteArrayAsync(Token);
            var row = bytes.Length == 0
                ? default
                : JsonSerializer.Deserialize<JsonElement>(bytes);

            return new Reply(response.StatusCode, row, response.Headers.ETag);
        }

        /// <summary>Calls the host and returns the body; a failed call fails the arrangement.</summary>
        internal async Task<JsonElement> RequireAsync(
            HttpMethod method,
            string path,
            object? body = null
        )
        {
            var reply = await CallAsync(method, path, body);
            if ((int)reply.Status is < 200 or > 299)
            {
                throw new InvalidOperationException(
                    $"{method} {path.Split('?')[0]} returned {(int)reply.Status}: {reply.Body.GetRawText()}");
            }

            return reply.Body;
        }

        internal Task<JsonElement> PatchDisplayNameAsync(
            string path,
            string value
        ) => RequireAsync(
            HttpMethod.Patch,
            path,
            new
            {
                schemas = ScimLiveCursorValues.PatchSchema,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "displayName",
                        value,
                    },
                },
            });

        private void Intercept(
            string? method,
            DbContextOptionsBuilder options
        )
        {
            // WHY: Patches signal their transaction; reads carry the observer of that moment, if the case set one.
            if (method == "PATCH")
            {
                options.AddInterceptors(Started);
            }
            else if (Observer is not null)
            {
                options.AddInterceptors(Observer);
            }
        }
    }

    /// <summary>
    /// Five users, one of them member of the group Alpha, paged two at a time by display name while a write renames
    /// the group right after a page counted its matches.
    /// </summary>
    private sealed class CursorLab : IAsyncDisposable
    {
        private const string Filter = "meta.resourceType eq \"User\" or displayName eq \"Alpha\"";

        private readonly bool _post;

        private CursorLab(
            CursorHost host,
            bool post
        )
        {
            Host = host;
            _post = post;
        }

        internal CursorHost Host { get; }

        internal string MemberId { get; private set; } = string.Empty;

        internal string GroupId { get; private set; } = string.Empty;

        internal JsonElement Original { get; private set; }

        public ValueTask DisposeAsync() => Host.DisposeAsync();

        internal static async Task<CursorLab> StartAsync(
            ScimTestDatabase database,
            bool post,
            bool backward,
            CancellationToken cancellationToken
        )
        {
            var host = await CursorHost.StartAsync(database, $"cursor-{post}-{backward}", cancellationToken);
            var lab = new CursorLab(host, post);
            await lab.CreateUsersAsync();

            return lab;
        }

        /// <summary>Reads one page of the cursor, by GET or by POST to <c>.search</c>.</summary>
        internal Task<Reply> PageAsync(
            string? cursor
        ) => new Dictionary<bool, Func<Task<Reply>>>
        {
            [false] = () => Host.CallAsync(HttpMethod.Get, PageQuery(cursor)),
            [true] = () => Host.CallAsync(HttpMethod.Post, ".search", SearchBody(cursor)),
        }[_post]();

        /// <summary>Returns the cursor of the second page, reached forward or backward from the last page.</summary>
        private async Task<string?> SecondPageCursorAsync(
            bool backward
        )
        {
            var first = await PageAsync(null);
            var forward = NextCursor(first);
            var steps = new Dictionary<bool, Func<Task<string?>>>
            {
                [false] = () => Task.FromResult(forward),
                [true] = async () =>
                {
                    var middle = await PageAsync(forward);
                    var last = await PageAsync(NextCursor(middle));

                    return last
                        .Body
                        .GetProperty("previousCursor")
                        .GetString();
                },
            };

            return await steps[backward]();
        }

        /// <summary>Arms a rename of the group that starts once the next page counted its matches.</summary>
        private void ArmRename() => Host.Observer = new ScimWriteAfterCount(
            async _ => await Host.PatchDisplayNameAsync("Groups/" + GroupId, "Zulu"),
            false,
            Host.Started.Started.Task);

        /// <summary>Reads the second page while the armed rename runs and waits for the rename.</summary>
        internal async Task<Reply> PageDuringTheRenameAsync(
            bool backward
        )
        {
            var cursor = await SecondPageCursorAsync(backward);
            ArmRename();
            var page = await PageAsync(cursor);
            await (Host.Observer?.Write ?? throw new InvalidOperationException("The page started no write.")).WaitAsync(
                Host.Token);

            Host.Observer = null;

            return page;
        }

        internal static string Version(
            JsonElement row
        ) => row
                .GetProperty("meta")
                .GetProperty("version")
                .GetString()
            ?? throw new InvalidOperationException("The resource has no version.");

        private static string? NextCursor(
            Reply page
        ) => page
            .Body
            .GetProperty("nextCursor")
            .GetString();

        private static string PageQuery(
            string? cursor
        ) => "?count=2&sortBy=displayName&filter="
            + Uri.EscapeDataString(Filter)
            + (cursor is null
                ? ""
                : "&cursor=" + Uri.EscapeDataString(cursor));

        private static JsonObject SearchBody(
            string? cursor
        )
        {
            var request = new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:SearchRequest"),
                ["count"] = 2,
                ["sortBy"] = "displayName",
                ["filter"] = Filter,
            };

            if (cursor is not null)
            {
                request["cursor"] = cursor;
            }

            return request;
        }

        private async Task CreateUsersAsync()
        {
            var ids = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var name in new[]
                {
                    "00",
                    "01",
                    "Member",
                    "Y1",
                    "Y2",
                })
            {
                var row = await Host.RequireAsync(
                    HttpMethod.Post,
                    "Users",
                    new
                    {
                        schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                        userName = name,
                        displayName = name,
                        nickName = "restricted",
                    });

                ids[name] = row
                    .GetProperty("id")
                    .GetString();
            }

            MemberId = ids["Member"] ?? throw new InvalidOperationException("The member has no id.");
            var group = await Host.RequireAsync(
                HttpMethod.Post,
                "Groups",
                new
                {
                    schemas = new[] { ScimIdentityResourceTypes.Group.BaseSchema.Id },
                    displayName = "Alpha",
                    members = new[]
                    {
                        new
                        {
                            value = MemberId,
                            type = "User",
                        },
                    },
                });

            GroupId = group
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The group has no id.");

            Original = await Host.RequireAsync(HttpMethod.Get, "Users/" + MemberId);
        }
    }

    /// <summary>The cursor policy and the key ring of one host instance.</summary>
    private sealed record CursorSettings
    {
        internal IDataProtectionProvider Keys { get; init; } = new ScimRetainedKeyRing();

        internal bool ReferenceOnly { get; init; }

        internal ScimSearchOptions Options { get; init; } = new();
    }

    private sealed class CursorContext : DbContext
    {
        public CursorContext(
            DbContextOptions<CursorContext> options
        ) : base(options) { }
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private readonly CursorSettings _settings;
        private readonly string _source;

        public Access(
            string source,
            CursorSettings settings
        )
        {
            _source = source;
            _settings = settings;
        }

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope("live-http", _source, "fixture"),
                new Uri("https://scim.example/scim"),
                _ => true,
                (_, field) => !field.Equals("nickName", StringComparison.OrdinalIgnoreCase),
                (_, _) => true,
                new ScimSearchGrant(null, "stable", _settings.Options)
                {
                    ReferenceOnly = _settings.ReferenceOnly,
                }));
    }
}
