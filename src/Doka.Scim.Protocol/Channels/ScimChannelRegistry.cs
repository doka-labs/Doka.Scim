namespace Doka.Scim.Protocol.Channels;

/// <summary>Holds the compiled channels of the host and maps each operation to exactly one of them.</summary>
/// <remarks>
///     WHY: The channel is resolved again on every authorization, so that a release recheck sees a changed caller
///     mapping; only the compiled field tables are kept, because the configuration is fixed at the start.
/// </remarks>
internal sealed partial class ScimChannelRegistry
{
    internal const string DefaultTenant = "default";
    internal const string DefaultSource = "default";

    private readonly Dictionary<string, ScimChannelEntry> _channels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScimChannelTenantFields> _tenants = new(StringComparer.Ordinal);

    public ScimChannelRegistry(
        IOptions<ScimChannelConfiguration> options
    )
    {
        var configuration = options.Value;
        List<string> errors = [];
        var policies = ScimChannelCompiler.Compile(configuration.Entries, errors);
        var feeds = ScimChannelFeedRule.Bind(policies, configuration.Feeds, errors);
        if (errors.Count != 0)
        {
            throw new OptionsValidationException(
                nameof(ScimChannelConfiguration),
                typeof(ScimChannelConfiguration),
                errors);
        }

        foreach (var (channel, policy) in policies)
        {
            _channels.Add(channel.Id, new ScimChannelEntry(channel, policy));
        }

        foreach (var (feed, channelId) in feeds)
        {
            _feeds.Add(feed, _channels[channelId]);
        }

        foreach (var tenant in _channels.Values.GroupBy(entry => entry.TenantId, StringComparer.Ordinal))
        {
            _tenants.Add(tenant.Key, new ScimChannelTenantFields(tenant));
        }

        ServiceBase = configuration.ServiceBase;
        Capabilities = configuration.Capabilities;
        AcceptsBasicAuthentication = policies.Any(entry => entry.Channel is
        {
            Kind: ScimChannelKind.Scim,
            AcceptBasicAuthentication: true,
        });
    }

    /// <summary>Gets whether at least one SCIM channel accepts HTTP Basic authentication from its callers.</summary>
    internal bool AcceptsBasicAuthentication { get; }

    /// <summary>Gets the service capabilities of discovery that no host resolver authorizes, or null.</summary>
    internal ScimServiceCapabilities? Capabilities { get; }

    /// <summary>Gets the service base of channels whose operations no host resolver authorizes, or null.</summary>
    internal Uri? ServiceBase { get; }

    /// <summary>Gets every configured channel in declaration order.</summary>
    internal IReadOnlyCollection<ScimChannelEntry> Channels => _channels.Values;

    /// <summary>Gets the grants and ranks of every channel of a tenant that has a configured channel.</summary>
    internal IScimChannelFields FieldsOf(
        string tenantId
    ) => _tenants[tenantId];

    /// <summary>Gets the configuration error for a host that registered no channels.</summary>
    internal static ScimProtocolException Missing() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "No SCIM channels are configured. Register them with AddScimChannels.");

    /// <summary>Returns the channels of the registry when the services hold one, or null.</summary>
    internal static ScimChannelRegistry? Of(
        IServiceProvider services
    ) => services.GetService<ScimChannelRegistry>();

    /// <summary>
    ///     Resolves the channel of an operation: an explicit channel id first, then the configured caller matches,
    ///     then the host's <see cref="IScimChannelResolver" />.
    /// </summary>
    /// <exception cref="ScimProtocolException">
    ///     With 403 when no channel or more than one channel applies, or the channel serves another kind of input.
    /// </exception>
    internal ScimChannelEntry Resolve(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string? channelId,
        ScimChannelKind kind
    )
    {
        var entry = Find(services, caller, channelId);

        // WHY: A channel is configured for one kind of input; a SCIM request mapped to a file or REST channel, or
        // the reverse, would gain the rights of a channel that another input owns.
        if (entry.Channel.Kind != kind)
        {
            if (services.GetService<ILoggerFactory>() is { } factory)
            {
                LogKind(factory.CreateLogger<ScimChannelRegistry>(), entry.Channel.Id, entry.Channel.Kind, kind);
            }

            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The channel of the caller serves another kind of input.");
        }

        return entry;
    }

    private ScimChannelEntry Find(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string? channelId
    )
    {
        if (channelId is not null)
        {
            return _channels.TryGetValue(channelId, out var named)
                ? named
                : throw Denied(services, LogUnknown, channelId);
        }

        ScimChannelEntry? match = null;
        foreach (var entry in _channels.Values)
        {
            if (!entry.Channel.CallerMatches.Any(candidate => Matches(candidate, caller)))
            {
                continue;
            }

            if (match is not null)
            {
                throw Denied(services, LogAmbiguous, match.Channel.Id + ", " + entry.Channel.Id);
            }

            match = entry;
        }

        if (match is not null)
        {
            return match;
        }

        var resolved = services
            .GetService<IScimChannelResolver>()
            ?.ResolveChannelId(caller);

        return resolved is not null && _channels.TryGetValue(resolved, out var fallback)
            ? fallback
            : throw Denied(services, LogUnknown, resolved ?? "none");
    }

    private static bool Matches(
        ScimChannelCallerMatch match,
        ClaimsPrincipal caller
    ) => caller.Identities.Any(identity => identity.IsAuthenticated
        && (match.AuthenticationScheme is null
            || string.Equals(identity.AuthenticationType, match.AuthenticationScheme, StringComparison.Ordinal))
        && identity.Claims.Any(claim => string.Equals(claim.Type, match.ClaimType, StringComparison.Ordinal)
            && string.Equals(claim.Value, match.ClaimValue, StringComparison.Ordinal)
            && (match.Issuer is null || string.Equals(claim.Issuer, match.Issuer, StringComparison.Ordinal))));

    private static ScimProtocolException Denied(
        IServiceProvider services,
        Action<ILogger, string> log,
        string channels
    )
    {
        if (services.GetService<ILoggerFactory>() is { } factory)
        {
            log(factory.CreateLogger<ScimChannelRegistry>(), channels);
        }

        return new ScimProtocolException(
            ScimHttpStatusCodes.Forbidden,
            null,
            "The caller is not mapped to exactly one channel.");
    }

    [LoggerMessage(
        4040,
        LogLevel.Warning,
        "A SCIM caller matches more than one configured channel ({Channels}); the request was refused.")]
    private static partial void LogAmbiguous(
        ILogger logger,
        string channels
    );

    [LoggerMessage(
        4041,
        LogLevel.Warning,
        "A SCIM caller maps to no configured channel (resolved: {Channel}); the request was refused.")]
    private static partial void LogUnknown(
        ILogger logger,
        string channel
    );

    [LoggerMessage(
        4042,
        LogLevel.Warning,
        "A {Input} request maps to channel {Channel} of kind {Kind}; the request was refused.")]
    private static partial void LogKind(
        ILogger logger,
        string channel,
        ScimChannelKind kind,
        ScimChannelKind input
    );
}
