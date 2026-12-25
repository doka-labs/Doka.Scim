using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    private const string Stored = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{Marks}}}"],"userName":"selector-subject",
         "displayName":"Stored",
         "emails":[{"value":"a@example.com","type":"work"},{"value":"b@example.com","type":"home"},
                   {"value":"c@example.com"}],
         "{{{Marks}}}":{"tags":["Red","blue","red","red ","cafe","caf\u00e9"],"codes":["Ab","ab","AB"],
           "entries":[{"kind":"Alpha","code":"Xy","note":"first"},{"kind":"alpha","code":"xy"},
                      {"kind":"beta","code":"XY","note":"last"}]}}
        """;

    private static ScimResourceTypeDefinition UserType() => new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Marks,
                    "Marks",
                    [
                        new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true),
                        new ScimAttributeDefinition(
                            "codes",
                            ScimAttributeType.Text,
                            multiValued: true,
                            caseExact: true),
                        new ScimAttributeDefinition(
                            "entries",
                            ScimAttributeType.Complex,
                            multiValued: true,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("kind", ScimAttributeType.Text),
                                new ScimAttributeDefinition("code", ScimAttributeType.Text, caseExact: true),
                                new ScimAttributeDefinition("note", ScimAttributeType.Text),
                            ]),
                        new ScimAttributeDefinition(
                            "vaults",
                            ScimAttributeType.Complex,
                            multiValued: true,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("name", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "pin",
                                    ScimAttributeType.Text,
                                    mutability: ScimMutability.WriteOnly,
                                    returned: ScimReturned.Never),
                            ]),
                    ]),
                false),
        ]);

    private static string? Attribute(
        JsonElement resource,
        string name
    )
    {
        var container = name == "emails"
            ? resource
            : resource.TryGetProperty(Marks, out var marks)
                ? marks
                : default;

        return container.ValueKind == JsonValueKind.Object && container.TryGetProperty(name, out var value)
            ? value.GetRawText()
            : null;
    }

    private static void AssertError(
        JsonElement error,
        int status,
        string? scimType,
        string detail
    )
    {
        Assert.Equal(
            status.ToString(CultureInfo.InvariantCulture),
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            scimType,
            error.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : null);

        Assert.Equal(
            detail,
            error
                .GetProperty("detail")
                .GetString());
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>The stored subject as one read sees it, with the rows its writes left behind.</summary>
    private sealed record Evidence(
        string Body,
        string? Version,
        int Journal,
        int Outbox
    );

    private sealed class Access : IScimProvisioningAccessResolver, IScimProtectedPatchSelectorAuthority
    {
        internal volatile bool ComparesPins;
        internal volatile string? DeniedReadField;

        public bool CanCompare(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition resourceType,
            string resourceId,
            string schemaId,
            string attributePath
        ) => ComparesPins && schemaId == Marks && attributePath == "vaults.pin";

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope("tenant", "source", "fixture"),
                new Uri("https://selector.example/scim"),
                _ => true,
                (_, field) => operation != ScimProvisioningOperation.Patch || field != DeniedReadField,
                (_, _) => true));
    }

    /// <summary>
    /// An application mapping that refuses one display name after the earlier mappings have staged their rows.
    /// </summary>
    private sealed class Veto : IScimResourceMapping<Host>
    {
        public Task StageAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        ) => change.After is not null
            && change.After.Resource.TryGetProperty("displayName", out var name)
            && name.ValueEquals("Vetoed")
                ? throw new ScimProtocolException(409, null, VetoDetail)
                : Task.CompletedTask;
    }

    private sealed class Site : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        private Site(
            WebApplication app,
            Access access,
            SaveGate saves
        )
        {
            _app = app;
            Access = access;
            Saves = saves;

            // WHY: The client serves one case only and ends with its one in-process server, so no pooled handler
            // is reused.
            // ReSharper disable once ShortLivedHttpClient
            _client = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(app.Urls.Single() + "/scim/"),
            };
        }

        internal Access Access { get; }

        internal SaveGate Saves { get; }

        private string Target { get; set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAndDisposeAsync();
        }

        internal static async Task<Site> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken,
            string stored = Stored
        )
        {
            var user = UserType();
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            ScimChallengeAuthentication.Register(builder.Services);
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Logging.ClearProviders();
            builder.Services.AddDataProtection();
            var access = new Access();
            builder.Services.AddSingleton<IScimProvisioningAccessResolver>(access);
            builder.Services.AddScimTestChannels(new ScimResourceCatalog([user]), "tenant");
            builder.Services.AddSingleton<IScimProtectedPatchSelectorAuthority>(access);
            builder.Services.AddSingleton<IScimCustomAttributeProtection>(
                new ScimCustomAttributeProtection(new ScimRetainedKeyRing()));

            var saves = new SaveGate();
            builder.Services.AddDbContext<Host>(options => database
                .UseHost(options)
                .UseScimStore("Select_")
                .AddInterceptors(saves));

            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<Host>();

            builder.Services.AddScoped<IScimResourceMapping<Host>>(_ => new ScimDeliveryMapping<Host>(
                new ScimDeliveryProfile(
                    "tenant",
                    "source",
                    "downstream",
                    "marks",
                    1,
                    user,
                    [
                        new ScimFilterPath(null, "displayName", null),
                        new ScimFilterPath(Marks, "tags", null),
                    ])));

            builder.Services.AddScoped<IScimResourceMapping<Host>, Veto>();

            var app = builder.Build();
            app.Use(async (http, next) =>
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "host"));
                await next();
            });

            app
                .MapGroup("/scim")
                .MapScimIdentities(resourceTypes: [user]);

            await using (var scope = app.Services.CreateAsyncScope())
            {
                await scope
                    .ServiceProvider
                    .GetRequiredService<Host>()
                    .GetService<IRelationalDatabaseCreator>()
                    .CreateTablesAsync(cancellationToken);
            }

            await app.StartAsync(cancellationToken);
            var site = new Site(app, access, saves);
            await site.CreateSubjectAsync(stored, cancellationToken);

            return site;
        }

        internal async Task<(HttpStatusCode Status, JsonElement Body)> PatchAsync(
            string body,
            CancellationToken cancellationToken
        )
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            using var response = await _client.PatchAsync(
                new Uri(Target, UriKind.Relative),
                content,
                cancellationToken);

            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

            return (response.StatusCode, document.RootElement.Clone());
        }

        internal async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
            HttpMethod method,
            string? body,
            string? ifMatch,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(Target, UriKind.Relative));
            if (ifMatch is not null)
            {
                request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
            }

            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            }

            using var response = await _client.SendAsync(request, cancellationToken);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

            return (response.StatusCode, document.RootElement.Clone());
        }

        /// <summary>Opens a service scope of the site, for example to observe its database.</summary>
        internal AsyncServiceScope CreateScope() => _app.Services.CreateAsyncScope();

        internal async Task<Evidence> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            using var response = await _client.GetAsync(new Uri(Target, UriKind.Relative), cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Host>();
            var journal = await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken);

            var outbox = await db
                .Set<ScimDeliveryMessage>()
                .CountAsync(cancellationToken);

            return new Evidence(body, response.Headers.ETag?.ToString(), journal, outbox);
        }

        private async Task CreateSubjectAsync(
            string stored,
            CancellationToken cancellationToken
        )
        {
            using var content = new StringContent(stored, Encoding.UTF8, "application/scim+json");
            using var created = await _client.PostAsync(new Uri("Users", UriKind.Relative), content, cancellationToken);

            if (created.StatusCode != HttpStatusCode.Created)
            {
                throw new InvalidOperationException("The arranged subject was not created.");
            }

            using var document = JsonDocument.Parse(await created.Content.ReadAsByteArrayAsync(cancellationToken));
            Target = "Users/"
                + document
                    .RootElement
                    .GetProperty("id")
                    .GetString();
        }
    }
}
