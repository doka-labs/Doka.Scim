namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Versioned, host-qualified mapping of members that one client sends outside any schema to attributes of one
///     resource type, for one tenant and source.
/// </summary>
/// <remarks>
///     The mapping applies to every write of the resource type and to the filters and attribute lists of its
///     searches. Responses, the journal and security events use the defined attributes only.
/// </remarks>
[PublicAPI]
public sealed partial class ScimMemberAgreement
{
    /// <summary>Creates an immutable agreement and checks every member and target against the resource type.</summary>
    /// <param name="tenantId">The tenant of the qualified client.</param>
    /// <param name="sourceId">The source of the qualified client.</param>
    /// <param name="clientId">The client that <see cref="IScimClientAgreementAuthority" /> identifies.</param>
    /// <param name="resourceType">The resource type whose requests carry the members.</param>
    /// <param name="version">A stable version of the agreed behavior.</param>
    /// <param name="members">
    ///     The undefined members by attribute path, as event 4030 reports them: <c>ExternalMail</c> at the root,
    /// <c>emails.ExternalMail</c> inside the elements of <c>emails</c>, or a member of an extension qualified by
    ///     its schema URN. Each has its target.
    /// </param>
    /// <exception cref="ArgumentException">A member is defined by the schema or a target cannot receive it.</exception>
    public ScimMemberAgreement(
        string tenantId,
        string sourceId,
        string clientId,
        ScimResourceTypeDefinition resourceType,
        string version,
        IReadOnlyDictionary<string, ScimMemberTarget> members
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(members);
        if (members.Count == 0)
        {
            throw new ArgumentException("Expected at least one agreed member.", nameof(members));
        }

        TenantId = tenantId;
        SourceId = sourceId;
        ClientId = clientId;
        ResourceType = resourceType;
        Version = version;
        Rules = members
            .Select(member => ScimMemberRule.Create(resourceType, member.Key, member.Value))
            .ToImmutableArray();

        if (Rules
            .GroupBy(rule => rule.Key, StringComparer.OrdinalIgnoreCase)
            .Any(group => group.Count() > 1))
        {
            throw new ArgumentException("An undefined member is agreed more than once.", nameof(members));
        }

        Members = members.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
        Usage = new ScimMemberUse(
            clientId,
            resourceType.Name,
            version,
            Convert.ToHexString(
                SHA256.HashData(
                    JsonSerializer.SerializeToUtf8Bytes(
                        Rules
                            .Select(rule => rule.Describe())
                            .Order(StringComparer.Ordinal)

                            // WHY: The fluent chain stays an explicit materialization instead of a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()))));
    }

    /// <summary>Gets the tenant of the qualified client.</summary>
    public string TenantId { get; }

    /// <summary>Gets the source of the qualified client.</summary>
    public string SourceId { get; }

    /// <summary>Gets the qualified client.</summary>
    public string ClientId { get; }

    /// <summary>Gets the resource type whose requests carry the members.</summary>
    public ScimResourceTypeDefinition ResourceType { get; }

    /// <summary>Gets the version of the agreed behavior.</summary>
    public string Version { get; }

    /// <summary>Gets the agreed members and their targets.</summary>
    public ImmutableDictionary<string, ScimMemberTarget> Members { get; }

    /// <summary>
    ///     Gets whether responses to the client show its members instead of their targets, where the client sent
    ///     them. The store records those places with each write, which requires an
    /// <see cref="IScimMemberCarrierStore" />.
    /// </summary>
    /// <remarks>
    ///     Use it for a client that reads its resources back and compares them, or that sends a read
    ///     representation back with PUT; without it such a client sees the targets and sends its members again.
    /// </remarks>
    public bool MirrorInResponses { get; init; }

    internal ImmutableArray<ScimMemberRule> Rules { get; }

    internal ScimMemberUse Usage { get; }

    /// <summary>Finds the agreement of the authenticated client for the resource type, or none.</summary>
    /// <exception cref="ScimProtocolException">More than one agreement matches.</exception>
    internal static (ScimMemberAgreement Agreement, IScimClientAgreementAuthority Authority)? Find(
        ScimOperationContext context,
        string tenant,
        string source,
        ScimResourceTypeDefinition type
    ) => Find(context.Services, context.Caller, tenant, source, type);

    /// <summary>
    ///     Maps the agreed members of a search's filters, attribute lists and sort path to their targets.
    /// </summary>
    internal static ScimSearchRequest MapSearch(
        ScimOperationContext context,
        ScimProvisioningScope scope,
        IEnumerable<ScimResourceTypeDefinition> types,
        ScimSearchRequest request
    )
    {
        foreach (var type in types)
        {
            if (Find(context, scope.TenantId, scope.SourceId, type) is not var (agreement, authority))
            {
                continue;
            }

            var mapped = 0;
            request = request.Remap(
                filter =>
                {
                    var result = ScimMemberRewrite.Filter(agreement, filter, out var count);
                    mapped += count;

                    return result;
                },
                path => Path(path, ScimMemberPathUse.Include),
                path => Path(path, ScimMemberPathUse.Exclude),
                path => Path(path, ScimMemberPathUse.Sort));

            if (agreement.Record(authority, mapped))
            {
                request = request.BindAgreement(agreement.Usage.Fingerprint);
            }

            string Path(
                string path,
                ScimMemberPathUse use
            )
            {
                var result = ScimMemberRewrite.Attribute(agreement, path, use, out var changed);
                if (changed)
                {
                    mapped++;
                }

                return result;
            }
        }

        return request;
    }

    /// <summary>Maps the agreed members of a response's attribute lists to their targets.</summary>
    internal static (string[]? Include, string[]? Exclude) MapSelection(
        ScimOperationContext context,
        string tenant,
        string source,
        IEnumerable<ScimResourceTypeDefinition> types,
        string[]? include,
        string[]? exclude
    )
    {
        foreach (var type in types)
        {
            if (Find(context, tenant, source, type) is not var (agreement, authority))
            {
                continue;
            }

            var mapped = 0;
            include = include
                ?.Select(path => Entry(path, ScimMemberPathUse.Include))
                .ToArray();

            exclude = exclude
                ?.Select(path => Entry(path, ScimMemberPathUse.Exclude))
                .ToArray();

            agreement.Record(authority, mapped);

            string Entry(
                string path,
                ScimMemberPathUse use
            )
            {
                var result = ScimMemberRewrite.Attribute(agreement, path, use, out var changed);
                if (changed)
                {
                    mapped++;
                }

                return result;
            }
        }

        return (include, exclude);
    }

    /// <summary>
    ///     Applies the member agreement of the client to a POST, PUT or PATCH body, then reports or refuses the
    ///     members that remain undefined. Returns the body to process and the member use it relied on, or null.
    /// </summary>
    internal static ReadOnlyMemory<byte> Prepare(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string method,
        ReadOnlyMemory<byte> body,
        int maximumDepth,
        out ScimMemberUse? usage,
        out ScimMemberCarrierWrite? carriers
    )
    {
        body = Map(
            services,
            caller,
            access.Scope.TenantId,
            access.Scope.SourceId,
            type,
            method,
            body,
            maximumDepth,
            out usage,
            out carriers);

        return ScimUnknownMemberNotice.Check(
            services,
            caller,
            access,
            type,
            method,
            body,
            maximumDepth);
    }

    /// <summary>Applies the member agreement of the client to a POST, PUT or PATCH body and records its use.</summary>
    private static ReadOnlyMemory<byte> Map(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string tenant,
        string source,
        ScimResourceTypeDefinition type,
        string method,
        ReadOnlyMemory<byte> body,
        int maximumDepth,
        out ScimMemberUse? usage,
        out ScimMemberCarrierWrite? carriers
    )
    {
        usage = null;
        carriers = null;
        if (method is not (ScimHttpMethods.Post or ScimHttpMethods.Put or ScimHttpMethods.Patch)
            || Find(services, caller, tenant, source, type) is not var (agreement, authority))
        {
            return body;
        }

        var collector = agreement.MirrorInResponses
            ? new ScimMemberCarrierCollector
            {
                ReplacesList = method == ScimHttpMethods.Put
                    || (method == ScimHttpMethods.Patch
                        && ScimMemberRewrite.ReplacesAgreedList(agreement, body, maximumDepth)),
            }
            : null;

        var effective = method == ScimHttpMethods.Patch
            ? ScimMemberRewrite.Patch(agreement, body, maximumDepth, collector, out var mapped)
            : ScimMemberRewrite.Resource(agreement, body, maximumDepth, collector, out mapped);

        carriers = collector is null
            ? null
            : agreement.CarrierWrite(collector.Locators(), collector.ReplacesList);

        if (!agreement.Record(authority, mapped))
        {
            return body;
        }

        usage = agreement.Usage;

        return effective;
    }

    private static (ScimMemberAgreement Agreement, IScimClientAgreementAuthority Authority)? Find(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string tenant,
        string source,
        ScimResourceTypeDefinition type
    )
    {
        // WHY: Without any member agreement the host's authority is not asked, so hosts that only use duplicate
        // agreements see exactly the calls they saw before.
        if (!services
            .GetServices<ScimMemberAgreement>()
            .Any())
        {
            return null;
        }

        var authority = services.GetService<IScimClientAgreementAuthority>();
        if (authority is null
            || caller.Identities.All(identity => !identity.IsAuthenticated)
            || authority.IdentifyClient(caller, tenant, source) is not { Length: > 0 } client)
        {
            return null;
        }

        var rules = Agreements(services, tenant, source, client, type.Name);
        if (rules.Length > 1)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The member agreement is ambiguous.");
        }

        return rules.Length == 0
            ? null
            : (rules[0], authority);
    }

    /// <summary>
    ///     Checks before a queued execution that the client and the agreement it was accepted under still hold.
    /// </summary>
    internal static bool StillAuthorized(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningScope scope,
        ScimMemberUse? usage
    )
    {
        if (usage is null)
        {
            return true;
        }

        if (caller.Identities.All(identity => !identity.IsAuthenticated)
            || services
                .GetService<IScimClientAgreementAuthority>()
                ?.IdentifyClient(caller, scope.TenantId, scope.SourceId)
            != usage.Client)
        {
            return false;
        }

        var rules = Agreements(services, scope.TenantId, scope.SourceId, usage.Client, usage.ResourceType);

        return rules.Length == 1 && rules[0].Usage == usage;
    }

    /// <summary>Records a use with the host and returns whether the request mapped any member.</summary>
    internal bool Record(
        IScimClientAgreementAuthority authority,
        int mapped
    )
    {
        if (mapped == 0)
        {
            return false;
        }

        authority.RecordUse(this, mapped);

        return true;
    }

    /// <summary>Describes the first client and resource type that more than one agreement names, or null.</summary>
    /// <remarks>WHY: It groups by exactly the values <see cref="Agreements" /> matches at run time.</remarks>
    internal static string? Conflict(
        IEnumerable<ScimMemberAgreement> agreements
    ) => agreements
        .GroupBy(agreement => (agreement.TenantId, agreement.SourceId, agreement.ClientId, agreement.ResourceType.Name))
        .Where(group => group
            .Skip(1)
            .Any())
        .Select(group => $"member agreement for client '{group.Key.ClientId}' and resource type '{group.Key.Name}' "
            + $"in tenant '{group.Key.TenantId}' and source '{group.Key.SourceId}'")
        .FirstOrDefault();

    private static ScimMemberAgreement[] Agreements(
        IServiceProvider services,
        string tenant,
        string source,
        string client,
        string resourceType
    ) => services
        .GetServices<ScimMemberAgreement>()
        .Where(rule => rule.TenantId == tenant
            && rule.SourceId == source
            && rule.ClientId == client
            && string.Equals(rule.ResourceType.Name, resourceType, StringComparison.Ordinal))
        .Take(2)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
