using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Mapping;

namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimTwoSourceAccountTests
{
    private const string FinanceFile = "finance-file";

    // WHY: The stages are the steps of one two-source journey in their original order; a test arranges the
    // journey up to the stage that precedes its own action.
    private enum Stage
    {
        Started,
        BaseCreated,
        CsvDenied,
        CsvApplied,
        CsvReplayed,
        LinkRefused,
        BaseLinked,
        NameOverridden,
        CsvLinked,
        BaseMember,
        CsvMember,
        CsvPaused,
        OverrideCleared,
        ExternalIdAdopted,
    }

    private sealed record Reply(
        HttpStatusCode Status,
        JsonElement Body
    );

    private sealed record ImportOutcome(
        ScimSourceSyncReport Report,
        string? Id
    );

    private sealed class Journey : IAsyncDisposable
    {
        internal const string CsvPatch =
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"Finance Name"},"""
            + """{"op":"replace","path":"active","value":false}]}""";

        internal const string ExternalIdPatch =
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"externalId","value":"directory-17"}]}""";

        internal const string BaseUser = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"active":"""
            + """true,"userName":"directory-login","externalId":"directory-17","displayName":"Directory Name"}""";

        internal const string CsvWriter = "finance-importer";
        internal const string CsvIntruder = "finance-intruder";

        private readonly WebApplication _app;
        private readonly Binding _binding;
        private readonly HttpClient _client;
        private readonly ScimSqliteFile _database;
        private readonly AsyncServiceScope _scope;

        private Journey(
            ScimSqliteFile database,
            WebApplication app,
            Binding binding
        )
        {
            _database = database;
            _app = app;
            _binding = binding;
            _scope = app.Services.CreateAsyncScope();
            _client = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
                BaseAddress = new Uri(app.Urls.Single() + "/scim/"),
            };

            Db = _scope.ServiceProvider.GetRequiredService<Host>();
            Admin = _scope.ServiceProvider.GetRequiredService<ScimAccountAdministration<Host>>();
        }

        internal static ScimProvisioningScope BaseScope { get; } = new("tenant", Base, "link-admin");
        internal static ScimProvisioningScope CsvScope { get; } = new(FinanceTenant, Csv, "link-admin");
        internal Host Db { get; }
        internal ScimAccountAdministration<Host> Admin { get; }
        internal string BaseId { get; private set; } = string.Empty;
        internal string CsvId { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _scope.DisposeAsync();
            await _app.StopAndDisposeAsync();
            await _database.DisposeAsync();
        }

        internal static string DepartmentPatch(
            string department
        ) => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + $$"""{"op":"replace","path":"{{s_enterprise}}:department","value":"{{department}}"}]}""";

        internal static async Task<Journey> ArrangeAsync(
            Stage stage,
            CancellationToken cancellationToken
        )
        {
            var journey = await StartAsync(cancellationToken);
            for (var next = Stage.BaseCreated; next <= stage; next++)
            {
                await journey.AdvanceAsync(next, cancellationToken);
            }

            return journey;
        }

        internal string OwnId(
            string principal
        ) => principal == "directory-client"
            ? BaseId
            : CsvId;

        internal string ForeignId(
            string principal
        ) => principal == "directory-client"
            ? CsvId
            : BaseId;

        internal async Task<Reply> SendAsync(
            string principal,
            HttpMethod method,
            string target,
            string? body,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
            request.Headers.Add("X-Test-Principal", principal);
            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
            }

            using var response = await _client.SendAsync(request, cancellationToken);

            return new Reply(
                response.StatusCode,
                JsonSerializer.Deserialize<JsonElement>(
                    await response.Content.ReadAsByteArrayAsync(cancellationToken)));
        }

        internal Task<Reply> GetAsync(
            string principal,
            string target,
            CancellationToken cancellationToken
        ) => SendAsync(principal, HttpMethod.Get, target, null, cancellationToken);

        internal Task<Reply> FindAsync(
            string principal,
            string externalId,
            CancellationToken cancellationToken
        ) => GetAsync(
            principal,
            "Users?startIndex=1&attributes=id,externalId&filter="
            + Uri.EscapeDataString("externalId eq " + JsonSerializer.Serialize(externalId)),
            cancellationToken);

        internal Task<Reply> PostMembershipAsync(
            string principal,
            string member,
            CancellationToken cancellationToken
        ) => SendAsync(
            principal,
            HttpMethod.Post,
            "Groups",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.Group.Id },
                    displayName = "readers",
                    members = new[] { new { value = member } },
                }),
            cancellationToken);

        /// <summary>
        ///     Runs the finance file, which creates its users as the main source of the finance inventory.
        /// </summary>
        internal async Task<ImportOutcome> ImportAsync(
            string caller,
            CancellationToken cancellationToken
        )
        {
            var channel = new ScimFileChannel(
                FinanceFile,
                new ScimFileResource(
                    new ScimImportMap(
                        ScimIdentityResourceTypes.User,
                        [
                            new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                            new ScimImportField(["cost"], new ScimFilterPath(s_enterprise, "costCenter", null)),
                        ]),
                    ["key"]),
                ScimSourceRemoval.Deactivate);

            await using var run = _app.Services.CreateAsyncScope();
            var report = await channel.RunAsync(
                new ScimFileRunHost(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, caller)], "job")),
                    run.ServiceProvider,
                    new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
                    new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System)),
                new ScimSourceSnapshot(
                    ScimSourceRow.ReadJsonArray(
                        """[{"key":"52","login":"finance-login","cost":"Private-Cost-52"}]"""u8.ToArray()),
                    []),
                ScimSourceSyncMode.Changes,
                cancellationToken);

            return new ImportOutcome(
                report,
                Assert.Single(report.Results)
                    .ResourceId);
        }

        internal async Task<UnauthorizedAccessException?> LinkWithoutApprovalAsync(
            CancellationToken cancellationToken
        )
        {
            await using var denied = _app.Services.CreateAsyncScope();
            var unauthorized = denied.ServiceProvider.GetRequiredService<ScimAccountAdministration<Host>>();
            try
            {
                await unauthorized.LinkAsync(CsvScope, Target, CsvId, s_account, 0, cancellationToken);
                return null;
            }
            catch (UnauthorizedAccessException refused)
            {
                return refused;
            }
        }

        internal void Approve(
            string source
        ) => _binding.Allow(
            source,
            source == Base
                ? BaseId
                : CsvId);

        /// <summary>Lets the host resolve every new User to the one local account.</summary>
        internal void ResolveEveryUser() => _binding.ResolvesEveryUser = true;

        internal Task<long> LinkAsync(
            string source,
            CancellationToken cancellationToken
        ) => source == Base
            ? Admin.LinkAsync(BaseScope, Target, BaseId, s_account, 0, cancellationToken)
            : Admin.LinkAsync(CsvScope, Target, CsvId, s_account, 0, cancellationToken);

        internal async Task ClearNameOverrideAsync(
            CancellationToken cancellationToken
        )
        {
            var paused = await Admin.InspectAsync(CsvScope, Target, CsvId, cancellationToken)
                ?? throw new InvalidOperationException("The finance link is missing.");

            await Admin.SetProfileOverrideAsync(
                BaseScope,
                Target,
                s_account,
                nameof(Account.Name),
                default,
                paused.TargetRevision ?? throw new InvalidOperationException("The finance link has no account."),
                cancellationToken);
        }

        internal Task<Account> LocalAsync(
            CancellationToken cancellationToken
        ) => Db
            .Accounts
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        internal Task<string[]> RightsAsync(
            CancellationToken cancellationToken
        ) => Db
            .Rights
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        private static async Task<Journey> StartAsync(
            CancellationToken cancellationToken
        )
        {
            var database = await ScimSqliteFile.CreateAsync(cancellationToken);
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddScimTestBudget();
            builder.Services.AddScimTestChallenge();
            builder
                .WebHost
                .UseKestrel()
                .UseUrls("http://127.0.0.1:0");

            builder.Logging.ClearProviders();
            builder.Services.AddDbContext<Host>(options => options
                .UseSqlite(database.ConnectionString, provider => provider.UseScim())
                .UseScimStore("Two_"));

            builder
                .Services
                .AddScimTestTransport()
                .AddScimResourceStore<Host>();

            builder.Services.AddSingleton(
                new ScimResourceIdAllocator((_, source, type) => type == "Group"
                    ? source + "-group"
                    : Guid
                        .NewGuid()
                        .ToString("D")));

            var user = ScimIdentityResourceTypes.User;
            var profile = new ScimProfileMap<Account>(user, "employee-fields", "1")
                .Text("displayName", account => account.Name)
                .Text(s_enterprise + ":costCenter", account => account.Cost)
                .Text(s_enterprise + ":department", account => account.Department)
                .Compile();

            var binding = new Binding(profile);
            AddAccountOwnership(builder.Services, profile, binding);
            builder.Services.AddSingleton<IScimProvisioningAccessResolver, Access>();
            builder.Services.AddScimTestChannels(
                ScimResourceCatalog.Standard,
                caller => caller.Identity?.Name == "directory-client"
                    ? "tenant"
                    : FinanceTenant,
                "tenant",
                FinanceTenant);

            string[] financeFields = ["externalId", "userName", s_enterprise + ":costCenter"];

            // WHY: The finance file shares its fields with the SCIM channel of the tenant, which the start allows only
            // with a rank for each writer; the SCIM channel of the test channels writes with rank 0.
            builder.Services.AddScimChannels(
                new ScimResourceCatalog([ScimIdentityResourceTypes.User]),
                channels => channels.Add(
                    new ScimChannel(
                        FinanceFile,
                        ScimChannelKind.File,
                        ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace,
                        [],
                        [
                            new ScimChannelResourceGrant(
                                "User",
                                financeFields,
                                financeFields,
                                financeFields.ToDictionary(field => field, _ => 0, StringComparer.Ordinal)),
                        ])
                    {
                        TenantId = FinanceTenant,
                    }));

            var app = builder.Build();
            UseTestPrincipals(app);
            app
                .MapGroup("/scim")
                .MapScimIdentities();

            await SeedLockedAccountAsync(app, cancellationToken);
            await app.StartAsync(cancellationToken);

            return new Journey(database, app, binding);
        }

        /// <summary>Projects the account with its group rights and lets each source own its profile fields.</summary>
        private static void AddAccountOwnership(
            IServiceCollection services,
            ScimProfileProjection<Account> profile,
            Binding binding
        )
        {
            services.AddSingleton(binding);
            services.AddScimAccountProjection<Host, Binding>(
                new ScimAccountPolicy(
                    "tenant",
                    Target,
                    1,
                    Base,
                    [
                        new ScimGroupRight(Base, Base + "-group", "app-read", "reader"),
                        new ScimGroupRight(
                            Csv,
                            Csv + "-group",
                            "finance-read",
                            "finance-reader",
                            Tenant: FinanceTenant),
                    ]) { LinkedTenants = [FinanceTenant] });

            services.AddScimManagedProfile<Host, Account>(
                new ScimManagedProfile<Account>(
                    "tenant",
                    Target,
                    1,
                    profile,
                    [
                        new ScimProfileOwner(nameof(Account.Name), [Base]),
                        new ScimProfileOwner(nameof(Account.Cost), [Csv]),
                        new ScimProfileOwner(nameof(Account.Department), [Base]),
                    ]));
        }

        /// <summary>Signs in the directory or the finance client named by the test principal header.</summary>
        private static void UseTestPrincipals(
            WebApplication app
        ) => app.Use(async (http, next) =>
        {
            var name = http
                .Request
                .Headers["X-Test-Principal"]
                .ToString();

            if (name is "directory-client" or "finance-client")
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], "fixture"));
            }

            await next();
        });

        /// <summary>Creates the schema and the local account that holds a local right and a security lock.</summary>
        private static async Task SeedLockedAccountAsync(
            WebApplication app,
            CancellationToken cancellationToken
        )
        {
            await using var setup = app.Services.CreateAsyncScope();
            var db = setup.ServiceProvider.GetRequiredService<Host>();
            await db.Database.EnsureCreatedAsync(cancellationToken);
            db.Accounts.Add(
                new Account
                {
                    Id = s_account.Key,
                    Incarnation = s_account.Incarnation,
                    LocalRight = true,
                    SecurityLocked = true,
                });

            await db.SaveChangesAsync(cancellationToken);
        }

        private async Task AdvanceAsync(
            Stage stage,
            CancellationToken cancellationToken
        )
        {
            switch (stage)
            {
                case Stage.BaseCreated:
                    var source = await RequireAsync(
                        "directory-client",
                        HttpMethod.Post,
                        "Users",
                        BaseUser,
                        HttpStatusCode.Created,
                        cancellationToken);

                    BaseId = source
                            .GetProperty("id")
                            .GetString()
                        ?? throw new InvalidOperationException("The created user has no id.");

                    break;
                case Stage.CsvDenied:
                    await ImportAsync(CsvIntruder, cancellationToken);
                    break;
                case Stage.CsvApplied:
                    CsvId = (await ImportAsync(CsvWriter, cancellationToken)).Id
                        ?? throw new InvalidOperationException("The arranged file created no user.");

                    break;
                case Stage.CsvReplayed:
                    await ImportAsync(CsvWriter, cancellationToken);
                    break;
                case Stage.LinkRefused:
                    await LinkWithoutApprovalAsync(cancellationToken);
                    break;
                case Stage.BaseLinked:
                    Approve(Base);
                    await LinkAsync(Base, cancellationToken);
                    break;
                case Stage.NameOverridden:
                    var before = await Admin.InspectAsync(BaseScope, Target, BaseId, cancellationToken)
                        ?? throw new InvalidOperationException("The directory link is missing.");

                    await Admin.SetProfileOverrideAsync(
                        BaseScope,
                        Target,
                        s_account,
                        nameof(Account.Name),
                        new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("Host Override")),
                        before.TargetRevision
                        ?? throw new InvalidOperationException("The directory link has no account."),
                        cancellationToken);

                    break;
                case Stage.CsvLinked:
                    Approve(Csv);
                    await LinkAsync(Csv, cancellationToken);
                    break;
                case Stage.BaseMember:
                    Require(
                        await PostMembershipAsync("directory-client", BaseId, cancellationToken),
                        HttpStatusCode.Created);

                    break;
                case Stage.CsvMember:
                    Require(
                        await PostMembershipAsync("finance-client", CsvId, cancellationToken),
                        HttpStatusCode.Created);

                    break;
                case Stage.CsvPaused:
                    await RequireAsync(
                        "finance-client",
                        HttpMethod.Patch,
                        "Users/" + CsvId,
                        CsvPatch,
                        HttpStatusCode.OK,
                        cancellationToken);

                    break;
                case Stage.OverrideCleared:
                    await ClearNameOverrideAsync(cancellationToken);
                    break;
                case Stage.ExternalIdAdopted:
                    await RequireAsync(
                        "finance-client",
                        HttpMethod.Patch,
                        "Users/" + CsvId,
                        ExternalIdPatch,
                        HttpStatusCode.OK,
                        cancellationToken);

                    break;
                case Stage.Started:
                default:
                    throw new ArgumentOutOfRangeException(nameof(stage), stage, null);
            }
        }

        private async Task<JsonElement> RequireAsync(
            string principal,
            HttpMethod method,
            string target,
            string body,
            HttpStatusCode expected,
            CancellationToken cancellationToken
        ) => Require(await SendAsync(principal, method, target, body, cancellationToken), expected);

        private static JsonElement Require(
            Reply reply,
            HttpStatusCode expected
        ) => reply.Status == expected
            ? reply.Body
            : throw new InvalidOperationException(
                "The journey step returned " + reply.Status + " instead of " + expected + ".");
    }
}
