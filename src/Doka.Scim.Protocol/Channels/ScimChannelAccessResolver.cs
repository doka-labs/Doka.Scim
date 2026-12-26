namespace Doka.Scim.Protocol.Channels;

/// <summary>
///     Authorizes an operation as one configured channel: the channel gates the operation and grants the fields,
///     and a registered host resolver decides the object and may narrow the fields.
/// </summary>
internal sealed class ScimChannelAccessResolver : IScimProvisioningAccessResolver
{
    private readonly string? _channelId;
    private readonly bool _concealUnlisted;
    private readonly IScimProvisioningAccessResolver? _host;
    private readonly ScimChannelKind _kind;
    private readonly ScimChannelRegistry _registry;
    private readonly IServiceProvider _services;

    private ScimChannelAccessResolver(
        IServiceProvider services,
        ScimChannelRegistry registry,
        string? channelId,
        ScimChannelKind kind,
        bool concealUnlisted
    )
    {
        _services = services;
        _registry = registry;
        _channelId = channelId;
        _kind = kind;
        _concealUnlisted = concealUnlisted;
        _host = services.GetService<IScimProvisioningAccessResolver>();
    }

    public async ValueTask<ScimProvisioningAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimResourceTypeDefinition resourceType,
        ScimProvisioningOperation operation,
        string? resourceId,
        CancellationToken cancellationToken
    )
    {
        var entry = _registry.Resolve(_services, caller, _channelId, _kind);
        var required = ScimChannelEntry.For(operation);
        if (_concealUnlisted && !entry.Allows(required))
        {
            return null;
        }

        entry.Demand(required);
        if (entry.Policy.For(resourceType) is not { } fields)
        {
            return null;
        }

        if (_host is null)
        {
            // WHY: Without a service base the channels cannot address a resource; a probe that only asks whether a
            // type is searchable, such as discovery, then sees no access instead of a configuration error.
            if (_concealUnlisted && _registry.ServiceBase is null)
            {
                return null;
            }

            return Build(entry, fields);
        }

        var access = await _host
            .ResolveAsync(caller, resourceType, operation, resourceId, cancellationToken)
            .ConfigureAwait(false);

        if (access is null)
        {
            return null;
        }

        if (access.Scope.TenantId != entry.TenantId)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The host access names another tenant than the configured channel.");
        }

        return access.ForChannel(entry.Channel, fields, _registry.FieldsOf(entry.TenantId));
    }

    /// <summary>Returns the channel resolver every authorization of the operation uses.</summary>
    /// <exception cref="ScimProtocolException">With 503 when the host configures no channels.</exception>
    /// <param name="services">The services of the operation's scope.</param>
    /// <param name="channelId">The explicit channel of the operation, or null to map the caller.</param>
    /// <param name="kind">The kind of input the operation comes from, which its channel must serve.</param>
    /// <param name="concealUnlisted">Answers an operation the channel does not list with no access, not 403.</param>
    internal static IScimProvisioningAccessResolver For(
        IServiceProvider services,
        string? channelId,
        ScimChannelKind kind,
        bool concealUnlisted = false
    ) => Find(services, channelId, kind, concealUnlisted) ?? throw ScimChannelRegistry.Missing();

    /// <summary>Returns the resolver of <see cref="For" />, or null when the host configures no channels.</summary>
    internal static IScimProvisioningAccessResolver? Find(
        IServiceProvider services,
        string? channelId,
        ScimChannelKind kind,
        bool concealUnlisted = false
    ) => ScimChannelRegistry.Of(services) is { } registry
        ? new ScimChannelAccessResolver(services, registry, channelId, kind, concealUnlisted)
        : null;

    /// <summary>Returns the channel of the caller and refuses an operation it does not list with 403.</summary>
    /// <exception cref="ScimProtocolException">With 503 when the host configures no channels.</exception>
    internal static ScimChannel Demand(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string? channelId,
        ScimChannelKind kind,
        ScimChannelOperations operation
    )
    {
        var entry = (ScimChannelRegistry.Of(services) ?? throw ScimChannelRegistry.Missing()).Resolve(
            services,
            caller,
            channelId,
            kind);

        entry.Demand(operation);

        return entry.Channel;
    }

    private ScimProvisioningAccess Build(
        ScimChannelEntry entry,
        ScimChannelResourcePolicy fields
    )
    {
        var channel = entry.Channel;
        var serviceBase = _registry.ServiceBase
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The channels configure no service base and no host resolver supplies one.");

        var scope = new ScimProvisioningScope(entry.TenantId, ScimChannelRegistry.DefaultSource, channel.Id);

        return new ScimProvisioningAccess(scope, serviceBase, _ => true, (_, _) => true, (_, _) => true).ForChannel(
            channel,
            fields,
            _registry.FieldsOf(entry.TenantId));
    }
}
