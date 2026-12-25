using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    /// <summary>
    /// An HTTP host whose user contacts project their assigned labels into the local account; one contact has no
    /// label but a write-only token, and the label converter records every label list it receives.
    /// </summary>
    private sealed class ContactLabels : IAsyncDisposable
    {
        internal const string Secret = "protected-sibling-only";
        private readonly WebApplication _app;
        private readonly ScimTestDatabase _database;
        private readonly AsyncServiceScope _verification;
        private int _step;

        private ContactLabels(
            ScimTestDatabase database
        )
        {
            _database = database;
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            ScimChallengeAuthentication.Register(builder.Services);
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Logging.ClearProviders();
            builder.Services.AddDataProtection();
            builder.Services.AddSingleton<IScimCustomAttributeProtection, ScimCustomAttributeProtection>();
            builder.Services.AddSingleton<IScimProvisioningAccessResolver, SourceAccess>();
            builder.Services.AddScimTestChannels(
                new ScimResourceCatalog([ScimAccountProjectionHostValues.ContactLabels.Type]),
                "tenant");

            builder.Services.AddDbContext<AccountsDb>(options => database.UseScim(options, "Ac_"));
            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<AccountsDb>();

            var fields = Fields();
            builder.Services.AddSingleton(new Host(fields));
            builder.Services.AddScimAccountProjection<AccountsDb, Host>(
                new ScimAccountPolicy("tenant", "app", 1, null, []) { LinkedTenants = ["partner"] });

            builder.Services.AddScimManagedProfile<AccountsDb, Account>(
                new ScimManagedProfile<Account>("tenant", "app", 1, fields, [new ScimProfileOwner("Name", ["owner"])]));

            _app = builder.Build();
            _app.Use(async (http, next) =>
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner")], "fixture"));
                await next();
            });

            _app
                .MapGroup("/scim")
                .MapScimIdentities(resourceTypes: [ScimAccountProjectionHostValues.ContactLabels.Type]);

            _verification = _app.Services.CreateAsyncScope();
            Db = _verification.ServiceProvider.GetRequiredService<AccountsDb>();
        }

        internal ConcurrentQueue<string[]> Received { get; } = new();

        internal AccountsDb Db { get; }

        // WHY: The client serves this case only and ends with its one in-process server, so no pooled handler is
        // reused.
        // ReSharper disable once ShortLivedHttpClient
        internal HttpClient Client { get; } = new() { Timeout = Timeout.InfiniteTimeSpan };

        internal string Path { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _verification.DisposeAsync();
            await _app.StopAndDisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<ContactLabels> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var contacts = new ContactLabels(await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken));
            await contacts.Db.Database.EnsureCreatedAsync(TestCancellationToken);
            contacts.Db.Accounts.Add(new Account { LocalGrant = true });
            await contacts.Db.SaveChangesAsync(TestCancellationToken);
            await contacts._app.StartAsync(TestCancellationToken);
            contacts.Client.BaseAddress = new Uri(contacts._app.Urls.Single() + "/scim/");

            return contacts;
        }

        /// <summary>
        /// Creates the subscriber and runs the first label patches, forgetting the labels they converted.
        /// </summary>
        internal async Task ArrangeAsync(
            int steps
        )
        {
            using var posted = await PostAsync();
            posted.EnsureSuccessStatusCode();
            while (_step < steps)
            {
                using var response = await PatchStepAsync(_step + 1);
                response.EnsureSuccessStatusCode();
            }

            Received.Clear();
        }

        /// <summary>
        /// Posts the subscriber with two labeled contacts and one unlabeled contact holding the token.
        /// </summary>
        internal async Task<HttpResponseMessage> PostAsync()
        {
            var user = JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["schemas"] =
                        new[]
                        {
                            ScimAccountProjectionHostValues.ContactLabels.Type.BaseSchema.Id,
                            ScimAccountProjectionHostValues.ContactLabels.Schema,
                        },
                    ["userName"] = "subscriber",
                    [ScimAccountProjectionHostValues.ContactLabels.Schema] = new
                    {
                        contacts = new object[]
                        {
                            new
                            {
                                value = "b",
                                label = "Bravo",
                            },
                            new
                            {
                                value = "private",
                                token = Secret,
                            },
                            new
                            {
                                value = "a",
                                label = "Alpha",
                            },
                        },
                    },
                });

            var posted = await SendAsync(HttpMethod.Post, "Users", user);
            if (posted.IsSuccessStatusCode)
            {
                var body = await posted.Content.ReadAsByteArrayAsync(TestCancellationToken);
                using var created = JsonDocument.Parse(body);
                Path = "Users/"
                    + created
                        .RootElement
                        .GetProperty("id")
                        .GetString();
            }

            return posted;
        }

        /// <summary>
        /// Sends the label patch of the step: replace the label of b, remove the label of a, remove the label of b.
        /// </summary>
        internal Task<HttpResponseMessage> PatchStepAsync(
            int step
        )
        {
            _step = step;

            return step switch
            {
                1 => PatchAsync("replace", "b", "Updated"),
                2 => PatchAsync("remove", "a", null),
                3 => PatchAsync("remove", "b", null),
                _ => throw new InvalidOperationException("The contact labels have no step " + step + "."),
            };
        }

        internal Task<Account> ReadLocalAsync() => Db
            .Accounts
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        private ScimProfileProjection<Account> Fields() => new ScimProfileMap<Account>(
                ScimAccountProjectionHostValues.ContactLabels.Type,
                "contact-labels",
                "v1")
            .ConvertValues<string, string?>(
                ScimAccountProjectionHostValues.ContactLabels.Schema + ":contacts.label",
                account => account.Name,
                labels =>
                {
                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    Received.Enqueue(labels.ToArray());
                    return string.Join(" / ", labels);
                })
            .Compile();

        private Task<HttpResponseMessage> PatchAsync(
            string op,
            string value,
            string? label
        )
        {
            var operation = new Dictionary<string, object>
            {
                ["op"] = op,
                ["path"] = ScimAccountProjectionHostValues.ContactLabels.Schema
                    + ":contacts[value eq "
                    + JsonSerializer.Serialize(value)
                    + "].label",
            };

            if (label is not null)
            {
                operation["value"] = label;
            }

            var input = JsonSerializer.Serialize(
                new
                {
                    schemas = ScimAccountProjectionHostValues.ContactLabels.PatchSchemas,
                    Operations = new[] { operation },
                });

            return SendAsync(HttpMethod.Patch, Path, input);
        }

        private async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string target,
            string body
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");

            return await Client.SendAsync(request, TestCancellationToken);
        }
    }
}
