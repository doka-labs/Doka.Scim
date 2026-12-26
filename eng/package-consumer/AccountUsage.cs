using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Provisioning;
using Doka.EntityFrameworkCore.Scim;
using Doka.Scim;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Discovery;
using Doka.Scim.Protocol.Provisioning;
using Doka.Scim.Protocol.Resources;
using Doka.Scim.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

/// <summary>
///     Shows how an application checks its own accounts behind SCIM answers: the effective status under a lock and an
///     override, and the rights of the application next to those of a SCIM group.
/// </summary>
internal static class AccountUsage
{
    internal const string Target = "accounts";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "consumer");

    /// <summary>
    ///     Changes a status and a membership over SCIM and checks the local account after each answer.
    /// </summary>
    /// <param name="ignoreDeactivation">
    ///     Whether the account host skips a deactivation. SCIM still answers 200, so only the check of the local account
    ///     can find the fault.
    /// </param>
    /// <param name="generation">
    ///     The generation of the account rules. The rules of a generation are fixed and each run names a new group, so a
    ///     further run on the same database passes the next generation.
    /// </param>
    internal static async Task RunAsync(
        bool ignoreDeactivation,
        long generation
    )
    {
        // The policy names the group by its id, so an administrator creates the group before the rule.
        string groupId;
        await using (var setup = await StartAsync(ignoreDeactivation, generation, []))
        {
            var group = await SendAsync(
                setup,
                HttpMethod.Post,
                "Groups",
                HttpStatusCode.Created,
                new JsonObject
                {
                    ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                    ["displayName"] = "Readers",
                });

            groupId = Id(group);
        }

        await using var host = await StartAsync(
            ignoreDeactivation,
            generation,
            [new ScimGroupRight(s_scope.SourceId, groupId, "readers", "reader")]);

        var user = ScimTestRequests.User();
        user["active"] = true;
        var userId = Id(await SendAsync(host, HttpMethod.Post, "Users", HttpStatusCode.Created, user));
        await ChangeAccountAsync(host, userId, account => account.LocalReader = true);

        var member = new JsonObject { ["value"] = userId };
        await PatchAsync(host, "Groups/" + groupId, "add", "members", new JsonArray(member));
        var joined = await ReadAccountAsync(host, userId);
        Verify(joined is { ScimReader: true, LocalReader: true }, "Right of the group");
        Verify(joined.EffectiveActive, "Active account");

        await PatchAsync(host, "Users/" + userId, "replace", "active", false);
        Verify(!(await ReadAccountAsync(host, userId)).EffectiveActive, "Deactivated account");

        await ChangeAccountAsync(host, userId, account => account.SecurityLocked = true);
        var reactivated = await PatchAsync(host, "Users/" + userId, "replace", "active", true);
        Verify(
            reactivated
                .GetProperty("active")
                .GetBoolean()
            && !(await ReadAccountAsync(host, userId)).EffectiveActive,
            "Security lock outlasts the activation");

        await ChangeAccountAsync(host, userId, account => account.SecurityLocked = false);
        await OverrideStatusAsync(host, userId, false);
        await PatchAsync(host, "Users/" + userId, "replace", "active", false);
        await PatchAsync(host, "Users/" + userId, "replace", "active", true);
        Verify(!(await ReadAccountAsync(host, userId)).EffectiveActive, "Local override outlasts the activation");

        await OverrideStatusAsync(host, userId, null);
        Verify((await ReadAccountAsync(host, userId)).EffectiveActive, "Status of the source after the override");

        await PatchAsync(host, "Groups/" + groupId, "remove", $"members[value eq \"{userId}\"]", null);
        var left = await ReadAccountAsync(host, userId);
        Verify(left is { ScimReader: false, LocalReader: true }, "Kept right of the application");
        Console.WriteLine("Account status, lock, override and right assertions passed.");
    }

    private static Task<ScimTestHost> StartAsync(
        bool ignoreDeactivation,
        long generation,
        ScimGroupRight[] rights
    ) => ScimTestHost.StartAsync(
        services =>
        {
            Factory.Register(services);
            services.AddSingleton(new AccountFault(ignoreDeactivation));
            services.AddScimAccountProjection<ApplicationContext, AccountHost>(
                new ScimAccountPolicy(s_scope.TenantId, Target, generation, s_scope.SourceId, rights));

            services.AddScimProvider();
            services.AddSingleton<IScimProxyTransportAuthority, ConfirmedTransport>();
            services
                .AddAuthentication(ChallengeOnly.Name)
                .AddScheme<AuthenticationSchemeOptions, ChallengeOnly>(ChallengeOnly.Name, _ => { });

            services.AddSingleton<IScimProvisioningAccessResolver, Access>();
            services.AddSingleton<IScimDiscoveryAccessResolver, Access>();
            services.AddScimChannels(
                new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]),
                channels => channels.Add(Access.Channel()));
        },
        app =>
        {
            // The test host listens on a loopback port of this process, so every request is the consumer's own.
            app.Use((http, next) =>
            {
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "consumer")], "integration-test"));

                return next(http);
            });

            app
                .MapGroup("/scim/v2")
                .MapScimIdentities(resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);
        },
        CancellationToken.None);

    private static Task<JsonElement> PatchAsync(
        ScimTestHost host,
        string resource,
        string op,
        string path,
        JsonNode? value
    )
    {
        var operation = new JsonObject
        {
            ["op"] = op,
            ["path"] = path,
        };

        if (value is not null)
        {
            operation["value"] = value;
        }

        return SendAsync(
            host,
            HttpMethod.Patch,
            resource,
            HttpStatusCode.OK,
            new JsonObject
            {
                ["schemas"] = new JsonArray(PatchSchema),
                ["Operations"] = new JsonArray(operation),
            });
    }

    private static async Task<JsonElement> SendAsync(
        ScimTestHost host,
        HttpMethod method,
        string resource,
        HttpStatusCode expected,
        JsonObject document
    )
    {
        var target = new Uri("/scim/v2/" + resource, UriKind.Relative);
        using var request = ScimTestRequests.Create(method, target, document);
        using var response = await host.Client.SendAsync(request);

        return await ScimTestRequests.ReadAsync(response, expected, CancellationToken.None);
    }

    private static async Task OverrideStatusAsync(
        ScimTestHost host,
        string userId,
        bool? status
    )
    {
        await using var services = host.Services.CreateAsyncScope();
        var administration = services
            .ServiceProvider
            .GetRequiredService<ScimAccountAdministration<ApplicationContext>>();

        var link = await administration.InspectAsync(s_scope, Target, userId, CancellationToken.None);
        if (link is not { Account: { } account, TargetRevision: { } revision })
        {
            throw new InvalidOperationException("The created user is linked to an account.");
        }

        await administration.SetStatusOverrideAsync(
            s_scope,
            Target,
            account,
            status,
            revision,
            null,
            CancellationToken.None);
    }

    private static async Task ChangeAccountAsync(
        ScimTestHost host,
        string userId,
        Action<Account> change
    )
    {
        await using var services = host.Services.CreateAsyncScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationContext>();
        change(await db.Accounts.SingleAsync(account => account.ScimId == userId));
        await db.SaveChangesAsync();
    }

    // A new scope reads what the request committed, not what a context still tracks.
    private static async Task<Account> ReadAccountAsync(
        ScimTestHost host,
        string userId
    )
    {
        await using var services = host.Services.CreateAsyncScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationContext>();

        return await db.Accounts.SingleAsync(account => account.ScimId == userId);
    }

    private static string Id(
        JsonElement resource
    ) => resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("A created resource has an id.");

    private static void Verify(
        bool observed,
        string check
    )
    {
        if (!observed)
        {
            throw new InvalidOperationException("Consumer assertion failed: " + check);
        }
    }
}

/// <summary>The fault the check run plants into the account host.</summary>
internal sealed record AccountFault(bool IgnoreDeactivation);

/// <summary>An account of the application, which owns its lock and its local right.</summary>
public sealed class Account
{
    [MaxLength(32)]
    public string Id { get; set; } = "";

    [MaxLength(64)]
    public string ScimId { get; set; } = "";

    public bool SecurityLocked { get; set; }
    public bool EffectiveActive { get; set; }
    public bool LocalReader { get; set; }
    public bool ScimReader { get; set; }
}

internal sealed class AccountHost : IScimAccountHost<ApplicationContext>
{
    private readonly AccountFault _fault;

    public AccountHost(
        AccountFault fault
    )
    {
        _fault = fault;
    }

    public async Task<ScimAccountIdentity?> ResolveAsync(
        ApplicationContext db,
        ScimProvisioningScope scope,
        string target,
        string userId,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, target);
        var account = db.Accounts.Local.SingleOrDefault(row => row.ScimId == userId)
            ?? await db.Accounts.SingleOrDefaultAsync(row => row.ScimId == userId, cancellationToken);

        if (account is null)
        {
            account = new Account
            {
                Id = Guid
                    .NewGuid()
                    .ToString("N"),
                ScimId = userId,
            };

            db.Accounts.Add(account);
        }

        return new ScimAccountIdentity(account.Id, account.Id);
    }

    public async Task<ScimLocalAccount> ReadAsync(
        ApplicationContext db,
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity account,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, target);
        var local = await RequireAsync(db, account, cancellationToken);

        return new ScimLocalAccount(
            true,
            local.SecurityLocked,
            db.Entry(local)
                .State
            == EntityState.Added);
    }

    public Task AuthorizeAsync(
        ApplicationContext db,
        ScimProvisioningScope scope,
        string target,
        string operation,
        string? userId,
        ScimAccountIdentity? account,
        CancellationToken cancellationToken
    )
    {
        // A real application checks the administrator here; the consumer is the only caller of this host.
        Demand(scope, target);

        return Task.CompletedTask;
    }

    public async Task ApplyAsync(
        ApplicationContext db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    )
    {
        Demand(scope, projection.Target);
        var account = await RequireAsync(db, projection.Account, cancellationToken);
        if (projection.EffectiveActive is { } active
            && (active || !_fault.IgnoreDeactivation))
        {
            account.EffectiveActive = active;
        }

        if (projection.RemoveProviderRights.Contains("reader"))
        {
            account.ScimReader = false;
        }

        if (projection.AddProviderRights.Contains("reader"))
        {
            account.ScimReader = true;
        }
    }

    private static void Demand(
        ScimProvisioningScope scope,
        string target
    )
    {
        if (scope is not { TenantId: "tenant", SourceId: "source", ActorId: "consumer" }
            || target != AccountUsage.Target)
        {
            throw new UnauthorizedAccessException("Application account access denied.");
        }
    }

    private static async Task<Account> RequireAsync(
        ApplicationContext db,
        ScimAccountIdentity identity,
        CancellationToken cancellationToken
    ) => await db.Accounts.FindAsync([identity.Key], cancellationToken)
        ?? throw new UnauthorizedAccessException("Unknown account.");
}
