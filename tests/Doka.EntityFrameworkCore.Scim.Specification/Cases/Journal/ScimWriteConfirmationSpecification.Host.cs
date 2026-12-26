using System.Net.Http.Headers;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimWriteConfirmationSpecification<TServer>
{
    /// <summary>
    /// An HTTP host whose user carries the tags old and keep; every conditional write names the entity tag of the
    /// creation, and a selector write also replaces the tag old.
    /// </summary>
    private sealed class ConfirmationHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ScimTestDatabase _database;
        private readonly AsyncServiceScope _di;
        private readonly bool _withSelector;
        private ConfirmationStage _stage = ConfirmationStage.Created;
        private EntityTagHeaderValue? _tag;

        private ConfirmationHost(
            ScimTestDatabase database,
            bool withSelector
        )
        {
            _database = database;
            _withSelector = withSelector;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            ScimChallengeAuthentication.Register(builder.Services);
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Logging.ClearProviders();
            builder.Services.AddDataProtection();
            builder.Services.AddSingleton<IScimProvisioningAccessResolver>(Access);
            builder.Services.AddScimTestChannels(new ScimResourceCatalog([ScimWriteConfirmationValues.User]), "tenant");
            builder.Services.AddDbContext<Host>(options => database
                .UseHost(options)
                .UseScimStore("Proof_"));

            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<Host>();

            _app = builder.Build();
            _app.Use(async (http, next) =>
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "host"));
                await next();
            });

            _app
                .MapGroup("/scim")
                .MapScimIdentities(resourceTypes: [ScimWriteConfirmationValues.User]);

            _di = _app.Services.CreateAsyncScope();
            Db = _di.ServiceProvider.GetRequiredService<Host>();
        }

        internal Access Access { get; } = new();

        private Host Db { get; }

        // WHY: The client serves this host only and ends with its one in-process server, so no pooled handler is
        // reused.
        // ReSharper disable once ShortLivedHttpClient
        internal HttpClient Client { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };

        internal string Target { get; private set; } = string.Empty;

        internal EntityTagHeaderValue? FirstTag { get; private set; }

        internal EntityTagHeaderValue? CreationTag => _tag;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _di.DisposeAsync();
            await _app.StopAndDisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<ConfirmationHost> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool withSelector
        )
        {
            var host = new ConfirmationHost(
                await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken),
                withSelector);

            await host
                .Db
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(TestCancellationToken);

            await host._app.StartAsync(TestCancellationToken);
            host.Client.BaseAddress = new Uri(host._app.Urls.Single() + "/scim/");
            await host.CreateUserAsync();

            return host;
        }

        /// <summary>Moves the user through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            ConfirmationStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        /// <summary>
        /// Renames the user; a conditional write sends the entity tag of the creation and, with the selector, also
        /// replaces the tag old.
        /// </summary>
        internal async Task<HttpResponseMessage> PatchAsync(
            string name,
            bool conditional = true
        )
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, new Uri(Target, UriKind.Relative));
            if (conditional)
            {
                request.Headers.IfMatch.Add(_tag ?? throw new InvalidOperationException("The user has no tag."));
            }

            var operations = new List<object>
            {
                new
                {
                    op = "replace",
                    path = "displayName",
                    value = name,
                },
            };

            if (_withSelector && conditional)
            {
                operations.Add(
                    new
                    {
                        op = "replace",
                        path = ScimWriteConfirmationValues.TagSchema + ":tags[value eq \"old\"]",
                        value = name,
                    });
            }

            request.Content = new StringContent(
                JsonSerializer.Serialize(
                    new
                    {
                        schemas = ScimWriteConfirmationValues.Patch,
                        Operations = operations,
                    }),
                Encoding.UTF8,
                "application/scim+json");

            return await Client.SendAsync(request, TestCancellationToken);
        }

        /// <summary>Removes the absent nickname under the entity tag of the creation.</summary>
        internal async Task<HttpResponseMessage> RemoveAbsentNickNameAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, new Uri(Target, UriKind.Relative));
            request.Headers.IfMatch.Add(_tag ?? throw new InvalidOperationException("The user has no tag."));
            request.Content = new StringContent(
                JsonSerializer.Serialize(
                    new
                    {
                        schemas = ScimWriteConfirmationValues.Patch,
                        Operations = new[]
                        {
                            new
                            {
                                op = "remove",
                                path = "nickName",
                            },
                        },
                    }),
                Encoding.UTF8,
                "application/scim+json");

            return await Client.SendAsync(request, TestCancellationToken);
        }

        internal Task<int> CountJournalAsync() => Db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken);

        private async Task CreateUserAsync()
        {
            using var body = new StringContent(
                $$$"""
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{ScimWriteConfirmationValues.TagSchema}}}"],
                 "userName":"maria-confirm","{{{ScimWriteConfirmationValues.TagSchema}}}":{"tags":["old","keep"]}}
                """,
                Encoding.UTF8,
                "application/scim+json");

            using var created = await Client.PostAsync(new Uri("Users", UriKind.Relative), body, TestCancellationToken);
            created.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await created.Content.ReadAsByteArrayAsync(TestCancellationToken));
            Target = "Users/"
                + document
                    .RootElement
                    .GetProperty("id")
                    .GetString();

            using var initial = await Client.GetAsync(new Uri(Target, UriKind.Relative), TestCancellationToken);
            _tag = initial.Headers.ETag ?? throw new InvalidOperationException("The user has no entity tag.");
        }

        // WHY: Each replay is judged against the write the stage before confirmed, and the grant switch of a stage
        // stays in force for the next one, as on a running host.
        private async Task EnterAsync(
            ConfirmationStage stage
        )
        {
            switch (stage)
            {
                case ConfirmationStage.FirstWritten:
                    using (var first = await PatchAsync("first"))
                    {
                        first.EnsureSuccessStatusCode();
                        FirstTag = first.Headers.ETag;
                    }

                    break;
                case ConfirmationStage.DeniedReplay:
                    Access.DenyDisplayName = true;
                    (await PatchAsync("first")).Dispose();
                    break;
                case ConfirmationStage.Replayed:
                    Access.DenyDisplayName = false;
                    (await PatchAsync("first")).Dispose();
                    break;
                case ConfirmationStage.OtherWritten:
                    using (var other = await PatchAsync("later", conditional: false))
                    {
                        other.EnsureSuccessStatusCode();
                    }

                    break;
                case ConfirmationStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        internal volatile bool DenyDisplayName;

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope("tenant", "source", "fixture"),
                ScimWriteConfirmationValues.Access.Service,
                _ => true,
                (_, _) => true,
                (_, field) => !DenyDisplayName || field != "displayName")
            {
                LogicalWrite = new ScimLogicalWriteIdentity("verified-operation", "client-instance", "grant"),
            });
    }
}
