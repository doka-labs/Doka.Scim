namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Versioned, host-qualified member resolution for one client, tenant, source, request method and route.
/// </summary>
[PublicAPI]
public sealed class ScimDuplicateAgreement
{
    /// <summary>Creates an immutable rule. Each canonical path explicitly chooses first or last occurrence.</summary>
    public ScimDuplicateAgreement(
        string tenantId,
        string sourceId,
        string clientId,
        string method,
        string endpoint,
        string version,
        IReadOnlyDictionary<string, ScimDuplicateChoice> paths
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(paths);
        if (!endpoint.StartsWith('/')
            || method is not (ScimHttpMethods.Post or ScimHttpMethods.Put or ScimHttpMethods.Patch))
        {
            throw new ArgumentException(
                "Expected a SCIM resource, Bulk or search route and a body-bearing method.",
                nameof(endpoint));
        }

        if (paths.Count == 0
            || paths.Any(path
                => string.IsNullOrEmpty(path.Key) || !path.Key.StartsWith('/') || !Enum.IsDefined(path.Value)))
        {
            throw new ArgumentException(
                "Expected explicit canonical member paths and valid selections.",
                nameof(paths));
        }

        TenantId = tenantId;
        SourceId = sourceId;
        ClientId = clientId;
        Method = method;
        Endpoint = endpoint;
        Version = version;
        Paths = paths.ToImmutableDictionary(StringComparer.Ordinal);
        Usage = new ScimDuplicateUse(
            clientId,
            method,
            endpoint,
            version,
            Convert.ToHexString(
                SHA256.HashData(
                    JsonSerializer.SerializeToUtf8Bytes(Paths.OrderBy(item => item.Key, StringComparer.Ordinal)))));
    }

    /// <summary>Trusted tenant.</summary>
    public string TenantId { get; }

    /// <summary>Trusted source.</summary>
    public string SourceId { get; }

    /// <summary>Authenticated client identifier.</summary>
    public string ClientId { get; }

    /// <summary>HTTP method in protocol spelling.</summary>
    public string Method { get; }

    /// <summary>Mounted canonical endpoint, with /{id} for an individual resource route.</summary>
    public string Endpoint { get; }

    /// <summary>Host-qualified policy revision.</summary>
    public string Version { get; }

    /// <summary>Explicit choices for eligible member paths.</summary>
    public ImmutableDictionary<string, ScimDuplicateChoice> Paths { get; }

    private ScimDuplicateUse Usage { get; }

    internal static bool StillAuthorized(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningScope scope,
        ScimDuplicateUse? usage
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

        var rules = Agreements(services, scope.TenantId, scope.SourceId, usage.Client, usage.Method, usage.Endpoint);

        return rules.Length == 1 && rules[0].Usage == usage;
    }

    /// <summary>Describes the first client, method and endpoint that more than one agreement names, or null.</summary>
    /// <remarks>
    ///     WHY: It groups by exactly the values <see cref="Agreements" /> matches at run time; the constructor admits
    ///     the method in upper case only.
    /// </remarks>
    internal static string? Conflict(
        IEnumerable<ScimDuplicateAgreement> agreements
    ) => agreements
        .GroupBy(agreement => (agreement.TenantId, agreement.SourceId, agreement.ClientId, agreement.Endpoint,
            agreement.Method))
        .Where(group => group
            .Skip(1)
            .Any())
        .Select(group => $"duplicate agreement for client '{group.Key.ClientId}' and {group.Key.Method} "
            + $"{group.Key.Endpoint} in tenant '{group.Key.TenantId}' and source '{group.Key.SourceId}'")
        .FirstOrDefault();

    private static ScimDuplicateAgreement[] Agreements(
        IServiceProvider services,
        string tenant,
        string source,
        string client,
        string method,
        string endpoint
    ) => services
        .GetServices<ScimDuplicateAgreement>()
        .Where(rule => rule.TenantId == tenant
            && rule.SourceId == source
            && rule.ClientId == client
            && rule.Endpoint == endpoint
            && string.Equals(rule.Method, method, StringComparison.OrdinalIgnoreCase))
        .Take(2)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    internal static ReadOnlyMemory<byte> Apply(
        ScimOperationContext context,
        string tenant,
        string source,
        string endpoint,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        ReadOnlyMemory<byte> body,
        Func<ScimOperationContext, ScimBodyLimits> limits
    )
    {
        if (Find(context, tenant, source, endpoint) is not { } match)
        {
            return body;
        }

        var (agreement, authority) = match;
        var receipt = new ScimDuplicateReceipt(agreement.Usage);
        var effective = agreement.Resolve(
            context,
            limits,
            types,
            body,
            0,
            receipt,
            out var removed);

        return agreement.Record(context, authority, effective, receipt, removed);
    }

    internal static async Task<ReadOnlyMemory<byte>> ApplyBulkAsync(
        ScimOperationContext context,
        ScimBulkAgreementBinding binding,
        Func<ScimOperationContext, ScimBodyLimits> limits,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        ReadOnlyMemory<byte> body,
        int maximumOperations,
        Func<int, string, CancellationToken, ValueTask<ScimMeBinding>> bindSubject,
        CancellationToken cancellationToken
    )
    {
        if (Find(context, binding.TenantId, binding.SourceId, "/Bulk") is not { } match)
        {
            return body;
        }

        var (agreement, authority) = match;
        var receipt = new ScimDuplicateReceipt(agreement.Usage);
        Dictionary<int, string>? aliases = null;
        var effective = agreement.Resolve(
            context,
            limits,
            types,
            body,
            maximumOperations,
            receipt,
            out var removed,
            Observe);

        if (aliases is not null)
        {
            var hasDirectSubject = false;
            foreach (var (index, method) in aliases)
            {
                try
                {
                    var subject = await bindSubject(index, method, cancellationToken)
                        .ConfigureAwait(false);

                    hasDirectSubject |= !subject.RedirectToResource;
                }
                catch (ScimProtocolException)
                {
                    // WHY: An unavailable alias retains its own Bulk error and cannot qualify its data.
                }
            }

            if (!hasDirectSubject)
            {
                return agreement.Record(context, authority, effective, receipt, removed);
            }

            receipt = new ScimDuplicateReceipt(agreement.Usage);
            effective = agreement.Resolve(
                context,
                limits,
                types,
                body,
                maximumOperations,
                receipt,
                out removed,
                (index, _) => binding.SubjectFor(index) is { RedirectToResource: false } subject
                    ? subject.ResourceType
                    : null);
        }

        return agreement.Record(context, authority, effective, receipt, removed);

        ScimResourceTypeDefinition? Observe(
            int index,
            string method
        )
        {
            (aliases ??= [])[index] = method;
            return null;
        }
    }

    private static (ScimDuplicateAgreement, IScimClientAgreementAuthority)? Find(
        ScimOperationContext context,
        string tenant,
        string source,
        string endpoint
    )
    {
        var authority = context.Services.GetService<IScimClientAgreementAuthority>();
        if (authority is null
            || context.Caller.Identities.All(identity => !identity.IsAuthenticated)
            || authority.IdentifyClient(context.Caller, tenant, source) is not { Length: > 0 } client)
        {
            return null;
        }

        var rules = Agreements(context.Services, tenant, source, client, context.Method, endpoint);
        if (rules.Length > 1)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The duplicate member agreement is ambiguous.");
        }

        return rules.Length == 0
            ? null
            : (rules[0], authority);
    }

    private ReadOnlyMemory<byte> Resolve(
        ScimOperationContext context,
        Func<ScimOperationContext, ScimBodyLimits> limits,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        ReadOnlyMemory<byte> body,
        int maximumOperations,
        ScimDuplicateReceipt receipt,
        out int removed,
        Func<int, string, ScimResourceTypeDefinition?>? resolveAlias = null
    )
    {
        var options = limits(context);

        return ScimJsonDuplicateResolution.Resolve(
            body,
            options.MaximumJsonDepth,
            Method,
            Endpoint,
            types,
            Paths,
            maximumOperations,
            out removed,
            receipt.Observe,
            options.MaximumPatchOperations,
            options.PatchPathLimits,
            resolveAlias);
    }

    private ReadOnlyMemory<byte> Record(
        ScimOperationContext context,
        IScimClientAgreementAuthority authority,
        ReadOnlyMemory<byte> effective,
        ScimDuplicateReceipt receipt,
        int removed
    )
    {
        if (removed > 0)
        {
            authority.RecordUse(this, removed);
            context.Set(receipt);
        }

        return effective;
    }
}
