using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Provisioning;
using Doka.EntityFrameworkCore.MySql;
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.MySql;
using Doka.EntityFrameworkCore.Scim.PostgreSql;
using Doka.EntityFrameworkCore.Scim.Sqlite;
using Doka.EntityFrameworkCore.Scim.SqlServer;
using Doka.Scim;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Delivery;
using Doka.Scim.Protocol.Discovery;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Provisioning;
using Doka.Scim.Protocol.Search;
using Doka.Scim.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Options;

if (args is ["reject-invalid-identifier"])
{
    await using var modelContext = new Factory().CreateDbContext([]);
    try
    {
        _ = modelContext.Model;
    }
    catch (InvalidOperationException failure) when (failure.Message.Contains(
        "SCIM database identifier",
        StringComparison.Ordinal))
    {
        return;
    }

    throw new InvalidOperationException("The selected prefix exceeds the provider limit for a physical SCIM table.");
}

if (args is ["verify-model"] or ["verify-supplied-model"])
{
    await using var modelContext = new Factory().CreateDbContext(args);
    Verify(
        modelContext.Model.GetType()
            .FullName
        == "Consumer.Compiled.ApplicationContextModel",
        "Generated EF model");

    Verify(
        modelContext
            .Model
            .FindEntityType(typeof(ScimUser))
            ?.GetTableName()
        == Environment.GetEnvironmentVariable("SCIM_TEST_PREFIX") + "ScimUsers",
        "Generated EF model prefix");

    return;
}

if (args is ["reject-wrong-compiled"]
    or ["reject-stale-compiled"]
    or ["reject-shape", _]
    or ["reject-supplied-shape", _])
{
    try
    {
        await using var modelContext = new Factory().CreateDbContext(args);
        _ = modelContext.Model;
    }
    catch (InvalidOperationException failure) when (failure.Message.Contains("SCIM", StringComparison.Ordinal)
        && (args.Length == 1 || failure.Message.Contains(args[1], StringComparison.Ordinal)))
    {
        Console.WriteLine("Incompatible compiled model rejected.");
        return;
    }

    throw new InvalidOperationException("The generated model silently accepted an incompatible SCIM store.");
}

if (args is ["seed-host"])
{
    await using var context = new Factory().CreateDbContext([]);
    await context.Database.OpenConnectionAsync();
    var serverVersion = context.Database.GetDbConnection()
        .ServerVersion;

    if (Environment.GetEnvironmentVariable("SCIM_TEST_SQLITE_NATIVE") is not null)
    {
        await using var verifyRuntime = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        verifyRuntime.CommandText = "SELECT sqlite_source_id()";
        var identity = (string?)await verifyRuntime.ExecuteScalarAsync();
        Verify(
            serverVersion == "3.46.1"
            && identity == "2024-08-13 09:16:08 c9c2ab54ba1f5f46360f1b4f35d849cd3f080e6fc2b6c60e91b16c63f69a1e33",
            "SQLite lower-bound source identity");
    }

    var engine = Environment.GetEnvironmentVariable("SCIM_TEST_ENGINE");
    if (engine is "mysql" or "mariadb")
    {
        await using var nativeVersion = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        nativeVersion.CommandText = "SELECT VERSION()";
        serverVersion = (string)(await nativeVersion.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("The server reports its version."));
    }

    var pin = Environment.GetEnvironmentVariable("SCIM_TEST_VERSION");
    if (engine == "sqlserver")
    {
        await using var nativeLevel = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        nativeLevel.CommandText = "SELECT CAST(compatibility_level AS int) FROM sys.databases WHERE name = DB_NAME()";
        Verify(
            (int)(await nativeLevel.ExecuteScalarAsync()
                ?? throw new InvalidOperationException("The server reports its compatibility level."))
            == int.Parse(
                Environment.GetEnvironmentVariable("SCIM_TEST_SQL_DB_LEVEL")
                ?? throw new InvalidOperationException("SQL Server runs name the expected compatibility level."),
                CultureInfo.InvariantCulture),
            "Native database compatibility");

        pin = pin switch
        {
            "2019" => "15.", "2022" => "16.", "2025" => "17.", _ => throw new ArgumentException("SQL Server line"),
        };
    }

    Console.WriteLine("Engine reported " + serverVersion);
    if (pin is not null)
    {
        Verify(serverVersion.StartsWith(pin, StringComparison.Ordinal), "Server image version");
    }

    context.Users.Add(new User { Name = "Existing account" });
    context.Groups.Add(new Group { Name = "Local administrators" });
    await context.SaveChangesAsync();
    await using var target = Factory.CreateTarget();
    await target.Database.EnsureCreatedAsync();

    return;
}

if (args is ["accounts"] or ["accounts-ignoring-deactivation"])
{
    var ignoreDeactivation = args is ["accounts-ignoring-deactivation"];
    await AccountUsage.RunAsync(ignoreDeactivation, ignoreDeactivation ? 2 : 1);

    return;
}

var testIdentity = Guid
    .NewGuid()
    .ToString("N");

await using var host = await ScimTestHost.StartAsync(
    services =>
    {
        Factory.Register(services);
        services.AddScimSharedTransactionMapping<ApplicationContext, SharedContext, SharedMapping>((_,
            connection,
            builder) => Factory.ConfigureConnection(builder, connection));

        services.AddScimTargetDelivery<ApplicationContext, Receiver>(
            new ScimDeliveryProfile(
                "tenant",
                "source",
                "consumer",
                "copy",
                1,
                ScimIdentityResourceTypes.User,
                [new ScimFilterPath(null, "userName", null)]));

        services.AddScimProvider();

        // The test listener speaks plain HTTP; this authority stands in for the TLS terminator of a deployment.
        services.AddSingleton<IScimProxyTransportAuthority, ConfirmedTransport>();

        // The consumer middleware sets the caller itself; the provider still needs a scheme to challenge others.
        services
            .AddAuthentication(ChallengeOnly.Name)
            .AddScheme<AuthenticationSchemeOptions, ChallengeOnly>(ChallengeOnly.Name, _ => { });

        // Pending deliveries must survive each restart until the final explicit dispatch.
        var workers = services
            .Where(entry => entry.ServiceType == typeof(IHostedService)
                && entry.ImplementationType?.Assembly == typeof(ScimProviderExtensions).Assembly)
            .ToArray();

        foreach (var worker in workers)
        {
            services.Remove(worker);
        }

        services.AddSingleton<IScimProvisioningAccessResolver, Access>();
        services.AddSingleton<IScimDiscoveryAccessResolver, Access>();
        services.AddScimChannels(
            new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]),
            channels => channels.Add(Access.Channel()));

        services.AddScoped<IScimCreateMapping<ApplicationContext>, LocalMapping>();
    },
    app =>
    {
        app.Use(async (http, next) =>
        {
            if (http.Request.Headers["X-Consumer-Test"] == testIdentity)
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "consumer")], "integration-test"));
            }

            await next();
        });

        var group = app.MapGroup("/scim/v2");
        group.MapScimIdentities(
            resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);
        group.MapScimBulk();
    },
    CancellationToken.None);

host.Client.DefaultRequestHeaders.Add("X-Consumer-Test", testIdentity);
const string resourceFile = "created-id.txt";
if (args is ["create"])
{
    const string firstPart =
        """{"method":"POST","path":"/Users","bulkId":"a","data":"""
        + """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}}""";

    var secondPart =
        """{"method":"POST","path":"/Users","bulkId":"b","data":"""
        + """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"second","ignored":"""
        + new string('[', 61)
        + new string(']', 61)
        + "}}";

    var envelope = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
        + firstPart
        + ","
        + secondPart
        + "]}";

    using var content = new StringContent(envelope, Encoding.UTF8, "application/scim+json");
    using var rejected = await host.Client.PostAsync(new Uri("/scim/v2/Bulk", UriKind.Relative), content);
    var errorDepth = await ScimTestRequests.ReadAsync(rejected, HttpStatusCode.BadRequest, CancellationToken.None);
    Verify(
        !errorDepth.TryGetProperty("scimType", out _)
        && errorDepth
            .GetProperty("detail")
            .GetString()
        == "JSON nesting exceeds the configured limit.",
        "Bulk depth policy");

    await using (var validation = host.Services.CreateAsyncScope())
    {
        var before = validation.ServiceProvider.GetRequiredService<ApplicationContext>();
        Verify(
            !await before
                .Set<ScimUser>()
                .AnyAsync()
            && !await before
                .Set<ScimJournalEntry>()
                .AnyAsync(),
            "No SCIM write or journal");

        Verify(!await before.Users.AnyAsync(row => row.ScimId != null), "No local account mapping");
        Verify(!await before.SharedReceipts.AnyAsync(), "No shared transaction mapping");
        Verify(
            !await before
                .Set<ScimDeliveryMessage>()
                .AnyAsync(),
            "No separate target delivery");
    }

    var user = ScimTestRequests.User();
    using var create = ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users", UriKind.Relative), user);
    using var created = await host.Client.SendAsync(create);
    var result = await ScimTestRequests.ReadAsync(created, HttpStatusCode.Created, CancellationToken.None);
    var id = result
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("Missing resource identity.");

    await File.WriteAllTextAsync(resourceFile, id);
    var group = new JsonObject
    {
        ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
        ["displayName"] = "Example",
        ["members"] = new JsonArray(
            new JsonObject
            {
                ["value"] = id,
                ["type"] = "User",
            }),
    };

    using var groupRequest = ScimTestRequests.Create(
        HttpMethod.Post,
        new Uri("/scim/v2/Groups", UriKind.Relative),
        group);

    using var groupResponse = await host.Client.SendAsync(groupRequest);
    var createdGroup = await ScimTestRequests.ReadAsync(groupResponse, HttpStatusCode.Created, CancellationToken.None);
    await File.WriteAllTextAsync(
        "group-id.txt",
        createdGroup
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The created group has an id."));

    using var duplicate = ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users", UriKind.Relative), user);
    using var conflict = await host.Client.SendAsync(duplicate);
    var error = await ScimTestRequests.ReadAsync(conflict, HttpStatusCode.Conflict, CancellationToken.None);
    Verify(
        error
            .GetProperty("scimType")
            .GetString()
        == "uniqueness",
        "Duplicate user");

    try
    {
        await ScimTestRequests.ReadAsync(conflict, HttpStatusCode.Created, CancellationToken.None);
        throw new InvalidOperationException("Incorrect expected status was accepted.");
    }
    catch (InvalidOperationException failure) when (failure.Message == "Expected SCIM HTTP 201, received 409.")
    {
        Console.WriteLine("Expected HTTP mismatch detected.");
    }
}
else if (args is not (["verify"] or ["wrong-mapping"] or ["verify-compiled"]))
{
    throw new ArgumentException("Expected seed-host, create, verify or wrong-mapping.");
}

var expectedId = await File.ReadAllTextAsync(resourceFile);
using var request = ScimTestRequests.Create(HttpMethod.Get, new Uri("/scim/v2/Users/" + expectedId, UriKind.Relative));
using var response = await host.Client.SendAsync(request);
var snapshot = await ScimTestRequests.ReadAsync(response, HttpStatusCode.OK, CancellationToken.None);
Verify(
    snapshot
        .GetProperty("id")
        .GetString()
    == expectedId,
    "Stable SCIM identity");

await using var check = host.Services.CreateAsyncScope();
var db = check.ServiceProvider.GetRequiredService<ApplicationContext>();
if (args is ["verify-compiled"])
{
    Verify(
        db.Model.GetType()
            .FullName
        == "Consumer.Compiled.ApplicationContextModel",
        "Generated model installed");
}

var name = snapshot
    .GetProperty("userName")
    .GetString();

Verify(await db.SharedReceipts.CountAsync(row => row.Subject == expectedId) == 1, "Second context shared transaction");
Verify(await db.Users.AnyAsync(u => u.Name == "Existing account"), "Existing host account");
Verify(await db.Groups.AnyAsync(g => g.Name == "Local administrators"), "Existing host group");
Verify(
    await db.Users.CountAsync(u => u.ScimId == expectedId && u.Name == name)
    == (args is ["wrong-mapping"]
        ? 2
        : 1),
    "Mapping cardinality");

Verify(
    await db
        .Set<ScimJournalEntry>()
        .AnyAsync(j => j.ResourceId == expectedId),
    "Journal continuity");

var groupId = await File.ReadAllTextAsync("group-id.txt");
Verify(
    snapshot
        .GetProperty("groups")
        .EnumerateArray()
        .Single()
        .GetProperty("value")
        .GetString()
    == groupId,
    "Group membership");

var scope = new ScimProvisioningScope("tenant", "source", "consumer");
var asyncStore = check.ServiceProvider.GetRequiredService<IScimAsyncStore>();
var eventStore = check.ServiceProvider.GetRequiredService<IScimSetStore>();
var cursorStore = check.ServiceProvider.GetRequiredService<IScimCursorStateStore>();
var feed = new ScimSetFeed(scope, "test-feed", "test-generation", "publisher", "recipient", "receiver");
const string transaction = "00000000000000000000000000000001";
byte[] sentinel = [0, 1, 0x7f, 0xff];
byte[] protectedBody = [0x80, 0x02];
if (args is ["create"])
{
    await asyncStore.AcceptAsync(
        new ScimAsyncIntent(
            transaction,
            scope,
            "User",
            "PATCH",
            expectedId,
            sentinel,
            protectedBody,
            new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero))
        {
            CollectionKey = ScimAsyncIntent.CollectionKeyFor(ScimIdentityResourceTypes.User),
        },
        CancellationToken.None);

    await eventStore.StageAsync(
        feed,
        false,
        new ScimSetItem("token-id", sentinel),
        Convert.ToHexString(SHA256.HashData(sentinel)),
        CancellationToken.None);

    await cursorStore.SaveAsync(
        scope,
        "test-cursor",
        sentinel,
        new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero),
        CancellationToken.None);
}

var pending = await asyncStore.FindAsync(transaction, scope, CancellationToken.None);
Verify(
    pending is { Completed: null }
    && pending.Intent.SubjectId == expectedId
    && pending.Intent.ProtectedRequest.SequenceEqual(sentinel)
    && pending.Intent.ProtectedSensitiveBody?.SequenceEqual(protectedBody) == true,
    "Pending operation and secret bytes");

var token = await eventStore.RecoverAsync(feed, false, "token-id", TimeSpan.FromDays(7), CancellationToken.None);
Verify(token?.ProtectedToken.SequenceEqual(sentinel) == true, "Pending SET");
Verify(
    (await cursorStore.ReadAsync(scope, "test-cursor", CancellationToken.None))?.SequenceEqual(sentinel) == true,
    "Cursor state");
await VerifyCursorDeadlineAsync(db, cursorStore, scope);
foreach (var entry in db.Model.GetEntityTypes())
{
    var clr = entry.ClrType;
    if (clr.Assembly != typeof(ScimCursorReference).Assembly
        || !clr.IsDefined(typeof(EditorBrowsableAttribute), inherit: false))
    {
        continue;
    }

    Verify(
        clr.IsVisible
        && clr.GetConstructors()
            .Length
        == 0
        && clr.GetProperties()
            .Length
        == 0,
        "EF infrastructure type surface");
}

var cursorType = db.Model.FindEntityType(typeof(ScimCursorReference))
    ?? throw new InvalidOperationException("The model maps cursor references.");
if (Environment.GetEnvironmentVariable("SCIM_TEST_QUALIFIED") == "1")
{
    Verify(cursorType.GetTableName() == ApplicationContext.CursorAlias, "Qualified cursor table");
    Verify(cursorType.GetSchema() == ApplicationContext.CursorSchema, "Qualified cursor schema");
    var probe = Guid
        .NewGuid()
        .ToString("N");

    await cursorStore.SaveAsync(
        scope,
        probe,
        sentinel,
        new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero),
        CancellationToken.None);
    Verify(
        (await cursorStore.ReadAsync(scope, probe, CancellationToken.None))?.SequenceEqual(sentinel) == true,
        "Quoted cursor INSERT");
}

Verify(
    typeof(ScimCursorReference).GetConstructors()
        .Length
    == 0
    && typeof(ScimCursorReference).GetProperties()
        .Length
    == 0,
    "Cursor type exposes only EF metadata identity");

Verify(
    cursorType
        .GetProperties()
        .Select(p => p.Name)
        .Order()
        .SequenceEqual(new[] { "ExpiresUtcTicks", "ProtectedState", "StorageKey" })
    && cursorType
        .GetProperties()
        .All(p => !p.IsNullable),
    "Cursor model shape");

var cursorEntry = await db
    .Set<ScimCursorReference>()
    .OrderBy(row => EF.Property<string>(row, "StorageKey"))
    .FirstAsync();

db.Remove(cursorEntry);
try
{
    await db.SaveChangesAsync();
    throw new InvalidOperationException("Direct delete bypassed the cursor store");
}
catch (InvalidOperationException failure) when (failure.Message
    == "SCIM cursor references are owned by the continuation store.")
{
    db.Entry(cursorEntry)
        .State = EntityState.Detached;
}

if (args is ["verify"]
    && Environment.GetEnvironmentVariable("SCIM_TEST_PREFIX") == "InstanceA_")
{
    var delivery = check
        .ServiceProvider
        .GetRequiredService<IScimDeliveryRegistration>()
        .Resolve(check.ServiceProvider);

    await using var target = Factory.CreateTarget();
    Verify(!await target.Deliveries.AnyAsync(), "Independent target has no early effect");
    Verify(
        await delivery.DispatchAsync(CancellationToken.None) == ScimDeliveryProgress.Confirmed,
        "Original outbox message");
    Verify(await delivery.DispatchAsync(CancellationToken.None) == ScimDeliveryProgress.Idle, "No duplicate message");
    Verify(
        await target.Deliveries.CountAsync(row => row.Subject == expectedId) == 1,
        "Independent target committed once");
}

Console.WriteLine("Host, resource, membership, mapping, journal and durable state assertions passed.");

static async Task VerifyCursorDeadlineAsync(
    ApplicationContext db,
    IScimCursorStateStore cursorStore,
    ScimProvisioningScope scope
)
{
    var deadline = new DateTimeOffset(
        2400,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero).AddTicks(7);

    var key = Guid
        .NewGuid()
        .ToString("N");

    var content = RandomNumberGenerator.GetBytes(32);
    await cursorStore.SaveAsync(scope, key, content, deadline, CancellationToken.None);
    var stored = await db
        .Set<ScimCursorReference>()
        .Where(row => EF.Property<byte[]>(row, "ProtectedState") == content)
        .Select(row => EF.Property<long>(row, "ExpiresUtcTicks"))
        .SingleAsync();

    Verify(
        stored == deadline.UtcTicks
        && (await cursorStore.ReadAsync(scope, key, CancellationToken.None))?.SequenceEqual(content) == true,
        "Integer UTC cursor deadline preserves 100-ns precision");
}

static void Verify(
    bool observed,
    string check
)
{
    if (!observed)
    {
        throw new InvalidOperationException("Consumer assertion failed: " + check);
    }
}

public sealed class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? ScimId { get; set; }
}

public sealed class Group
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class ApplicationContext : DbContext
{
    public ApplicationContext(
        DbContextOptions<ApplicationContext> options
    ) : base(options) { }

    public DbSet<SharedReceipt> SharedReceipts => Set<SharedReceipt>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<Account> Accounts => Set<Account>();

    internal static string CursorAlias => Environment.GetEnvironmentVariable("SCIM_TEST_ENGINE") switch
    {
        "mariadb" or "mysql" => "Host `cursor` state",
        "sqlserver" => "Host ]cursor] state",
        _ => "Host \"cursor\" state",
    };

    internal static string? CursorSchema
        => Environment.GetEnvironmentVariable("SCIM_TEST_ENGINE") is "postgres" or "sqlserver"
            ? "Host integration"
            : null;

    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        if (Environment.GetEnvironmentVariable("SCIM_TEST_QUALIFIED") == "1")
        {
            modelBuilder
                .Entity<ScimResourceRecord>()
                .Property<string>("IdSort")
                .HasColumnName("Sort " + CursorAlias);

            modelBuilder
                .Entity<ScimCursorReference>()
                .ToTable(CursorAlias, CursorSchema);

            modelBuilder
                .Entity<ScimCursorReference>()
                .Property<byte[]>("ProtectedState")
                .HasColumnName("Value " + CursorAlias);
        }

        switch (Environment.GetEnvironmentVariable("SCIM_TEST_BAD_NAME"))
        {
            case "column":
                modelBuilder
                    .Entity<ScimCursorReference>()
                    .Property<byte[]>("ProtectedState")
                    .HasColumnName(new string('C', 200));

                break;
            case "schema":
                modelBuilder
                    .Entity<ScimCursorReference>()
                    .ToTable("CursorStates", new string('S', 200));

                break;
        }
    }
}

public sealed class Factory : IDesignTimeDbContextFactory<ApplicationContext>
{
    private static int SqlServerLevel => int.Parse(
        Environment.GetEnvironmentVariable("SCIM_TEST_SQL_EF_LEVEL") ?? "150",
        CultureInfo.InvariantCulture);

    private static string? Prefix => Environment.GetEnvironmentVariable("SCIM_TEST_PREFIX");

    public ApplicationContext CreateDbContext(
        string[] args
    )
    {
        var builder = new DbContextOptionsBuilder<ApplicationContext>();
        Configure(builder);
        if (args is ["verify-supplied-model"] or ["reject-supplied-shape", _])
        {
            var type = typeof(ApplicationContext).Assembly.GetType(
                "Consumer.Compiled.ApplicationContextModel",
                throwOnError: true)
                ?? throw new InvalidOperationException("The compiled model type exists.");

            builder.UseModel(
                (IModel)(type.GetProperty("Instance")?.GetValue(null)
                    ?? throw new InvalidOperationException("The compiled model exposes its instance.")));
        }

        if (Prefix is { } prefix)
        {
            builder.UseScimStore(prefix);
        }

        return new ApplicationContext(builder.Options);
    }

    internal static void Register(
        IServiceCollection services
    )
    {
        services.AddDbContext<ApplicationContext>(Configure);
        services.AddScimResourceStore<ApplicationContext>(Prefix);
    }

    private static void Configure(
        DbContextOptionsBuilder builder
    ) => Configure(builder, Environment.GetEnvironmentVariable("SCIM_TEST_CONNECTION") ?? "Data Source=host.sqlite");

    internal static TargetContext CreateTarget()
    {
        var builder = new DbContextOptionsBuilder<TargetContext>();
        Configure(
            builder,
            Environment.GetEnvironmentVariable("SCIM_TEST_TARGET_CONNECTION") ?? "Data Source=target.sqlite");

        return new TargetContext(builder.Options);
    }

    internal static void ConfigureConnection(
        DbContextOptionsBuilder builder,
        DbConnection connection
    )
    {
        var version = Environment.GetEnvironmentVariable("SCIM_TEST_VERSION") ?? "";
        switch (Environment.GetEnvironmentVariable("SCIM_TEST_ENGINE"))
        {
            case "mariadb":
                builder.UseMySql(
                    connection,
                    MySqlServerVersion.MariaDb(Version.Parse(version)),
                    mysql => mysql.UseScim());
                break;
            case "mysql":
                builder.UseMySql(
                    connection,
                    MySqlServerVersion.MySql(Version.Parse(version)),
                    mysql => mysql.UseScim());
                break;
            case "postgres":
                builder.UseNpgsql(connection, pg => pg.SetPostgresVersion(Version.Parse(version)).UseScim());
                break;
            case "sqlserver":
                builder.UseSqlServer(connection, sql => sql.UseCompatibilityLevel(SqlServerLevel).UseScim());
                break;
            default:
                builder.UseSqlite(connection, sqlite => sqlite.UseScim());
                break;
        }
    }

    private static void Configure(
        DbContextOptionsBuilder builder,
        string connection
    )
    {
        var version = Environment.GetEnvironmentVariable("SCIM_TEST_VERSION") ?? "";
        switch (Environment.GetEnvironmentVariable("SCIM_TEST_ENGINE"))
        {
            case "mariadb":
                builder.UseMySql(
                    connection,
                    MySqlServerVersion.MariaDb(Version.Parse(version)),
                    mysql => mysql.UseScim());
                break;
            case "mysql":
                builder.UseMySql(
                    connection,
                    MySqlServerVersion.MySql(Version.Parse(version)),
                    mysql => mysql.UseScim());
                break;
            case "postgres":
                builder.UseNpgsql(connection, pg => pg.SetPostgresVersion(Version.Parse(version)).UseScim());
                break;
            case "sqlserver":
                builder.UseSqlServer(connection, sql => sql.UseCompatibilityLevel(SqlServerLevel).UseScim());
                break;
            default:
                builder.UseSqlite(connection, sqlite => sqlite.UseScim());
                break;
        }
    }
}

/// <summary>Never authenticates a caller; it only answers the challenge for anonymous requests.</summary>
internal sealed class ChallengeOnly : AuthenticationHandler<AuthenticationSchemeOptions>
{
    internal const string Name = "challenge";

    public ChallengeOnly(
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
        => Task.FromResult(AuthenticateResult.NoResult());
}

internal sealed class ConfirmedTransport : IScimProxyTransportAuthority
{
    public Task<bool> AcceptAsync(
        HttpContext context,
        CancellationToken cancellationToken
    ) => Task.FromResult(true);
}

internal sealed class Access : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
{
    public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimDiscoveryEndpoint endpoint,
        CancellationToken cancellationToken
    ) => new(
        caller.FindFirst("sub")
            ?.Value
        == "consumer"
            ? new ScimDiscoveryAccess(
                "tenant",
                "source",
                new Uri("https://scim.example/scim/v2/"),
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group])
            : null);

    public ValueTask<ScimProvisioningAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimResourceTypeDefinition type,
        ScimProvisioningOperation operation,
        string? resourceId,
        CancellationToken cancellationToken
    ) => new(
        caller.FindFirst("sub")
            ?.Value
        == "consumer"
            ? new ScimProvisioningAccess(
                new ScimProvisioningScope("tenant", "source", "consumer"),
                new Uri("https://scim.example/scim/v2/"),
                _ => true,
                (_, _) => true,
                (_, _) => true)
            : null);

    /// <summary>
    ///     Declares the consumer client as a channel that may read and write every field of users and groups.
    /// </summary>
    internal static ScimChannel Channel() => new(
        "consumer",
        ScimChannelKind.Scim,
        ScimChannelOperations.Read
        | ScimChannelOperations.Create
        | ScimChannelOperations.Replace
        | ScimChannelOperations.Patch
        | ScimChannelOperations.Delete
        | ScimChannelOperations.Bulk,
        [ScimChannelCallerMatch.ByScheme("integration-test", "sub", "consumer")],
        [Everything(ScimIdentityResourceTypes.User), Everything(ScimIdentityResourceTypes.Group)])
    {
        TenantId = "tenant",
    };

    private static ScimChannelResourceGrant Everything(
        ScimResourceTypeDefinition type
    )
    {
        var fields = type
            .BaseSchema
            .Attributes
            .Select(attribute => (Path: attribute.Name, attribute.Mutability))
            .Concat(type.Extensions.SelectMany(extension => extension
                .Schema
                .Attributes
                .Select(attribute => (Path: extension.Schema.Id + ":" + attribute.Name, attribute.Mutability))))
            .Append((Path: "externalId", Mutability: ScimMutability.ReadWrite))
            .ToList();

        return new ScimChannelResourceGrant(
            type.Name,
            fields
                .Select(field => field.Path)
                .ToList(),
            fields
                .Where(field => field.Mutability != ScimMutability.ReadOnly)
                .Select(field => field.Path)
                .ToList());
    }
}

internal sealed class LocalMapping : IScimCreateMapping<ApplicationContext>
{
    public Task StageAsync(
        ApplicationContext db,
        ScimProvisioningScope scope,
        ScimStoredResource resource,
        CancellationToken cancellationToken
    )
    {
        if (resource.UserName is { } name)
        {
            db.Users.Add(
                new User
                {
                    Name = name,
                    ScimId = resource.Id,
                });
        }

        return Task.CompletedTask;
    }
}

internal sealed class Receiver : IScimTargetReceiver
{
    public bool CanRepeatUnknown => true;

    public Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    ) => Task.FromResult(
        operation.ResourceType == "User"
        && operation.ResourceId == File.ReadAllText("created-id.txt")
        && operation.Mapping == "copy"
        && fields.Count == 1);

    public async Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    )
    {
        if (!values
            .GetRawText()
            .Contains("scim-test-", StringComparison.Ordinal))
        {
            return new ScimTargetResult(ScimTargetOutcome.Permanent);
        }

        await using var target = Factory.CreateTarget();
        await using var transaction = await target.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        if (!await target.Deliveries.AnyAsync(row => row.Id == operation.MessageId, cancellationToken))
        {
            target.Deliveries.Add(
                new ReceivedDelivery
                {
                    Id = operation.MessageId,
                    Subject = operation.ResourceId,
                });

            await target.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return new ScimTargetResult(ScimTargetOutcome.Confirmed);
    }
}

public sealed class SharedReceipt
{
    public int Id { get; set; }
    public string Subject { get; set; } = "";
}

public sealed class SharedContext : DbContext
{
    public SharedContext(
        DbContextOptions<SharedContext> options
    ) : base(options) { }

    public DbSet<SharedReceipt> SharedReceipts => Set<SharedReceipt>();
}

internal sealed class SharedMapping : IScimResourceMapping<SharedContext>
{
    public Task StageAsync(
        SharedContext db,
        ScimProvisioningScope scope,
        ScimResourceChange change,
        CancellationToken cancellationToken
    )
    {
        if (change.Type == ScimIdentityResourceTypes.User
            && change.Before is null
            && change.After is { } after)
        {
            db.SharedReceipts.Add(
                new SharedReceipt
                {
                    Subject = after
                        .Resource
                        .GetProperty("id")
                        .GetString()
                        ?? throw new InvalidOperationException("A written resource has an id."),
                });
        }

        return Task.CompletedTask;
    }
}

public sealed class ReceivedDelivery
{
    public string Id { get; set; } = "";
    public string Subject { get; set; } = "";
}

public sealed class TargetContext : DbContext
{
    public TargetContext(
        DbContextOptions<TargetContext> options
    ) : base(options) { }

    public DbSet<ReceivedDelivery> Deliveries => Set<ReceivedDelivery>();
}
