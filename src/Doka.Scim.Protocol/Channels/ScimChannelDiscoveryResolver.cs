namespace Doka.Scim.Protocol.Channels;

/// <summary>
///     Derives the discovery view of a caller from its configured channel. A registered host discovery resolver
///     decides the tenant binding and may only narrow the view.
/// </summary>
internal sealed class ScimChannelDiscoveryResolver : IScimDiscoveryAccessResolver
{
    private readonly string? _channelId;
    private readonly IScimDiscoveryAccessResolver? _host;
    private readonly ScimChannelKind _kind;
    private readonly ScimChannelRegistry _registry;
    private readonly IServiceProvider _services;

    private ScimChannelDiscoveryResolver(
        IServiceProvider services,
        ScimChannelRegistry registry,
        string? channelId,
        ScimChannelKind kind
    )
    {
        _services = services;
        _registry = registry;
        _channelId = channelId;
        _kind = kind;
        _host = services.GetService<IScimDiscoveryAccessResolver>();
    }

    public async ValueTask<ScimDiscoveryAccess?> ResolveAsync(
        ClaimsPrincipal caller,
        ScimDiscoveryEndpoint endpoint,
        CancellationToken cancellationToken
    )
    {
        // WHY: An anonymous caller has no channel; whether it may discover anything stays the host's decision.
        if (_channelId is null
            && caller.Identities.All(identity => !identity.IsAuthenticated))
        {
            return _host is null
                ? null
                : await _host
                    .ResolveAsync(caller, endpoint, cancellationToken)
                    .ConfigureAwait(false);
        }

        var entry = _registry.Resolve(_services, caller, _channelId, _kind);
        ScimDiscoveryAccess? access;
        if (_host is null)
        {
            // WHY: Without a service base the channels describe no discovery view, as a host without a discovery
            // resolver did before; operations then run without the service capabilities of discovery.
            if (_registry.ServiceBase is not { } serviceBase)
            {
                return null;
            }

            access = new ScimDiscoveryAccess(
                entry.TenantId,
                ScimChannelRegistry.DefaultSource,
                serviceBase,
                _ => true,
                (_, _) => true,
                capabilities: _registry.Capabilities);
        }
        else
        {
            access = await _host
                .ResolveAsync(caller, endpoint, cancellationToken)
                .ConfigureAwait(false);

            if (access is null)
            {
                return null;
            }

            // WHY: A discovery view of another tenant describes nothing the channel may use; it is no view for the
            // channel, as an operation compares the inventory of its service capabilities the same way.
            if (access.TenantId != entry.TenantId)
            {
                return null;
            }
        }

        return access.ForChannel(entry);
    }

    /// <summary>Returns the discovery resolver of an operation, or null when the host configures no channels.</summary>
    /// <param name="services">The services of the operation's scope.</param>
    /// <param name="channelId">The explicit channel of the operation, or null to map the caller.</param>
    /// <param name="kind">The kind of input the operation comes from, which its channel must serve.</param>
    internal static IScimDiscoveryAccessResolver? Find(
        IServiceProvider services,
        string? channelId,
        ScimChannelKind kind
    ) => ScimChannelRegistry.Of(services) is { } registry
        ? new ScimChannelDiscoveryResolver(services, registry, channelId, kind)
        : null;

    /// <summary>Returns the resolver of <see cref="Find" />.</summary>
    /// <exception cref="ScimProtocolException">With 503 when the host configures no channels.</exception>
    internal static IScimDiscoveryAccessResolver For(
        IServiceProvider services,
        string? channelId,
        ScimChannelKind kind
    ) => Find(services, channelId, kind) ?? throw ScimChannelRegistry.Missing();
}
