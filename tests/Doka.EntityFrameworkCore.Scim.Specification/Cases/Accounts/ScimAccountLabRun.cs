using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>One opened application: a service scope with its store, administration and delivery.</summary>
internal sealed class ScimAccountLabRun : IAsyncDisposable
{
    private readonly CancellationToken _cancellationToken;
    private readonly DbConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    internal ScimAccountLabRun(
        ServiceProvider provider,
        DbConnection connection,
        CancellationToken cancellationToken
    )
    {
        _provider = provider;
        _connection = connection;
        _cancellationToken = cancellationToken;
        _scope = provider.CreateAsyncScope();
    }

    internal IServiceProvider Provider => _provider;
    internal IServiceProvider Services => _scope.ServiceProvider;
    internal EfScimStore<ScimAccountLabDb> Store => Services.GetRequiredService<EfScimStore<ScimAccountLabDb>>();

    internal ScimAccountAdministration<ScimAccountLabDb> Admin
        => Services.GetRequiredService<ScimAccountAdministration<ScimAccountLabDb>>();

    private static ScimProvisioningScope Scope => new("tenant", "hr", "admin");

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    internal async Task<string> UserAsync(
        ScimProvisioningScope scope,
        bool? active = null,
        string name = "one"
    ) => (await Store.CreateUserAsync(scope, new ScimUserCreate(name, Active: active), _cancellationToken)).Id;

    /// <summary>Replaces the User with its name and an optional status.</summary>
    internal Task<ScimResourceSnapshot> StatusAsync(
        ScimProvisioningScope scope,
        string id,
        bool? active,
        string name = "one"
    )
    {
        var body = new JsonObject { ["userName"] = name };
        if (active is { } value)
        {
            body["active"] = value;
        }

        return ReplaceAsync(scope, ScimIdentityResourceTypes.User, id, body);
    }

    internal Task<ScimResourceSnapshot> MembersAsync(
        ScimProvisioningScope scope,
        string group,
        params string[] members
    ) => ReplaceAsync(
        scope,
        ScimIdentityResourceTypes.Group,
        group,
        new JsonObject
        {
            ["displayName"] = "group",
            ["members"] = new JsonArray(
                members
                    .Select(JsonNode (member) => new JsonObject { ["value"] = member })
                    .ToArray()),
        });

    internal Task<ScimResourceSnapshot> ReplaceAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        JsonObject document
    )
    {
        document["schemas"] = new JsonArray(type.BaseSchema.Id);

        return Store.ReplaceAsync(
            scope,
            type,
            id,
            ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(document), type),
            null,
            _cancellationToken);
    }

    /// <summary>Patches a User with the JSON text of its operations.</summary>
    internal Task<ScimResourceSnapshot> PatchAsync(
        ScimProvisioningScope scope,
        string id,
        string operations
    ) => Store.PatchAsync(
        scope,
        ScimIdentityResourceTypes.User,
        id,
        ScimPatchParser.Parse(
            Encoding.UTF8.GetBytes(
                $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operations}}]}"""),
            ScimIdentityResourceTypes.User),
        null,
        _cancellationToken);

    internal Task DeleteAsync(
        ScimProvisioningScope scope,
        string id
    ) => Store.DeleteAsync(scope, ScimIdentityResourceTypes.User, id, null, _cancellationToken);

    internal async Task<ScimAccountLinkState> InspectAsync(
        ScimProvisioningScope scope,
        string id
    ) => await Admin.InspectAsync(scope, "app", id, _cancellationToken)
        ?? throw new InvalidOperationException("The user has no account link.");

    internal async Task<long> DetachAsync(
        ScimProvisioningScope scope,
        string id
    ) => await Admin.DetachAsync(scope, "app", id, (await InspectAsync(scope, id)).Revision, _cancellationToken);

    internal async Task<long> LinkAsync(
        ScimProvisioningScope scope,
        string id,
        string key = "main"
    )
    {
        var link = await Admin.InspectAsync(scope, "app", id, _cancellationToken);

        return await Admin.LinkAsync(
            scope,
            "app",
            id,
            new ScimAccountIdentity(key, "incarnation-1"),
            link?.Revision ?? 0,
            _cancellationToken);
    }

    /// <summary>Advances an account to the generation of this run.</summary>
    internal async Task<long> ReconcileAsync(
        string key = "main"
    )
    {
        var identity = new ScimAccountIdentity(key, "incarnation-1");
        var preview = await Admin.PreviewAsync(Scope, "app", identity, _cancellationToken);

        return await Admin.ReconcileAsync(Scope, "app", identity, preview.TargetRevision, _cancellationToken);
    }

    internal async Task<long> OverrideAsync(
        bool? value,
        DateTimeOffset? expires = null,
        string key = "main"
    )
    {
        var identity = new ScimAccountIdentity(key, "incarnation-1");
        var preview = await Admin.PreviewAsync(Scope, "app", identity, _cancellationToken);

        return await Admin.SetStatusOverrideAsync(
            Scope,
            "app",
            identity,
            value,
            preview.TargetRevision,
            expires,
            _cancellationToken);
    }

    /// <summary>Delivers every queued message in order. A variant without an outbox has nothing to do.</summary>
    internal async Task DeliverAsync()
    {
        if (Services.GetService<IScimDeliveryRegistration>() is not { } registration)
        {
            return;
        }

        var progress = ScimDeliveryProgress.Confirmed;
        while (progress == ScimDeliveryProgress.Confirmed)
        {
            progress = await registration
                .Resolve(Services)
                .DispatchAsync(_cancellationToken);
        }

        if (progress != ScimDeliveryProgress.Idle)
        {
            throw new InvalidOperationException($"The delivery ended with {progress}.");
        }
    }

    /// <summary>Approves the delivery policy of this run after an earlier generation, if there is an outbox.</summary>
    internal async Task ActivateDeliveryAsync(
        long earlier
    )
    {
        if (Services.GetService<IScimDeliveryRegistration>() is not { } registration)
        {
            return;
        }

        var dispatcher = (EfScimDeliveryDispatcher<ScimAccountLabDb>)registration.Resolve(Services);
        if (!await dispatcher.ActivatePolicyAsync(
            new ScimProvisioningScope("tenant", "account-admin", "admin"),
            "1",
            (_, _, _, _) => true,
            earlier,
            _cancellationToken))
        {
            throw new InvalidOperationException("The delivery policy was not activated.");
        }
    }

    /// <summary>Delivers one message, whatever its outcome is.</summary>
    internal Task<ScimDeliveryProgress> DeliverOneAsync() => Services
        .GetRequiredService<IScimDeliveryRegistration>()
        .Resolve(Services)
        .DispatchAsync(_cancellationToken);
}
