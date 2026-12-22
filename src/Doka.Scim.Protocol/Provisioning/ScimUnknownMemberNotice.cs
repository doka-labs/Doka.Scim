namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Reports request members that no schema defines, or refuses them where the connection asks for it.</summary>
/// <remarks>
///     WHY: RFC 7644 lets a service provider ignore such members, and the binder does. A client that relies on one
///     otherwise loses data without any trace, so each name is logged once per client and resource type. Only names
///     are logged, never values, because a value can carry personal data.
/// </remarks>
internal static partial class ScimUnknownMemberNotice
{
    private const int RemembersAtMost = 4096;
    private const int NamesInDetail = 3;

    private static readonly ConditionalWeakTable<ILoggerFactory, ConcurrentDictionary<string, byte>> s_logged = new();

    /// <summary>
    ///     Checks a POST, PUT or PATCH body after the member agreement of its client was applied, and returns it
    ///     without the members of fields the caller can neither read nor write.
    /// </summary>
    /// <exception cref="ScimProtocolException">
    ///     The connection refuses unknown members and the body carries one or a hidden field, or a PATCH path names
    ///     a hidden field.
    /// </exception>
    internal static byte[] Check(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string method,
        byte[] body,
        int maximumDepth
    ) => Inspect(
            services,
            caller,
            access,
            type,
            method,
            body,
            maximumDepth)
        ?? body;

    /// <summary>
    ///     Checks a POST, PUT or PATCH body like the overload for an array, and returns it without hidden members.
    /// </summary>
    internal static ReadOnlyMemory<byte> Check(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string method,
        ReadOnlyMemory<byte> body,
        int maximumDepth
    ) => Inspect(
            services,
            caller,
            access,
            type,
            method,
            body,
            maximumDepth)
        ?? body;

    private static byte[]? Inspect(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string method,
        ReadOnlyMemory<byte> body,
        int maximumDepth
    )
    {
        if (method is not (ScimHttpMethods.Post or ScimHttpMethods.Put or ScimHttpMethods.Patch)
            || body.IsEmpty)
        {
            return null;
        }

        var scope = access.Scope;
        List<string> hidden = [];
        var stripped = ScimHiddenMembers.Strip(
            type,
            method,
            body,
            maximumDepth,
            (schema, path)
                => !IsImplicit(path) && !scope.CanReadField(schema, path) && !scope.CanWriteField(schema, path),
            ScimChannelElements.HiddenElements(scope, type),
            hidden);

        var names = Scan(type, method, stripped ?? body, maximumDepth, out var found);
        foreach (var name in hidden.Where(name => names.Count < NamesInDetail * 4 && IsName(name)))
        {
            names.Add(name);
        }

        if (!found
            && hidden.Count == 0)
        {
            return stripped;
        }

        if (access.RejectUnknownMembers)
        {
            throw Rejection(names);
        }

        Log(services, caller, access.Scope, type, names);

        return stripped;
    }

    /// <summary>Returns the error that rejects a request carrying the named members that no schema defines.</summary>
    internal static ScimProtocolException Rejection(
        IReadOnlyCollection<string> names
    ) => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidSyntax,
        names.Count == 0
            ? "The request carries members that no schema defines."
            : "The request carries members that no schema defines: "
            + string.Join(", ", names.Take(NamesInDetail))
            + ".");

    private static bool IsImplicit(
        string path
    ) => path is ScimAttributeNames.Id or ScimAttributeNames.Schemas or ScimAttributeNames.Meta
        || path.StartsWith(ScimAttributeNames.Meta + ".", StringComparison.Ordinal);

    [LoggerMessage(
        4030,
        LogLevel.Warning,
        "A SCIM client sent the member {Member} that no schema of {ResourceType} defines; it was ignored. Client "
        + "{Client}, tenant {TenantId}, source {SourceId}.")]
    private static partial void Ignored(
        ILogger logger,
        string member,
        string resourceType,
        string client,
        string tenantId,
        string sourceId
    );

    private static List<string> Scan(
        ScimResourceTypeDefinition type,
        string method,
        ReadOnlyMemory<byte> body,
        int maximumDepth,
        out bool found
    )
    {
        var names = new List<string>();
        var any = false;
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = maximumDepth });
            Action<string> unknown = name =>
            {
                any = true;
                if (names.Count < NamesInDetail * 4
                    && IsName(name)
                    && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
            };

            if (method == ScimHttpMethods.Patch)
            {
                ScimUnknownMembers.ScanPatch(type, document.RootElement, unknown);
            }
            else
            {
                ScimUnknownMembers.ScanResource(type, document.RootElement, unknown);
            }
        }
        catch (JsonException)
        {
            // WHY: An unreadable body is left to the strict reader, which reports it with its own error.
        }

        found = any;

        return names;
    }

    private static void Log(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        List<string> names
    )
    {
        if (names.Count == 0
            || services.GetService<ILoggerFactory>() is not { } factory)
        {
            return;
        }

        var client = caller.Identities.Any(identity => identity.IsAuthenticated)
            ? services
                .GetService<IScimClientAgreementAuthority>()
                ?.IdentifyClient(caller, scope.TenantId, scope.SourceId)
            : null;

        client = string.IsNullOrEmpty(client)
            ? "unidentified"
            : client;

        // WHY: The logger factory is a singleton of the host, so the remembered names last as long as the host.
        var logged = s_logged.GetValue(factory, _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));
        var logger = factory.CreateLogger(typeof(ScimUnknownMemberNotice));
        foreach (var name in names)
        {
            var key = string.Join('\n', scope.TenantId, scope.SourceId, client, type.Name, name.ToUpperInvariant());
            if (logged.Count >= RemembersAtMost
                || !logged.TryAdd(key, 0))
            {
                continue;
            }

            Ignored(logger, name, type.Name, client, scope.TenantId, scope.SourceId);
        }
    }

    /// <summary>
    ///     Gets whether a reported path consists of attribute names, so that it is safe to log and return.
    /// </summary>
    private static bool IsName(
        string path
    )
    {
        var colon = path.LastIndexOf(':');
        var local = colon < 0
            ? path
            : path[(colon + 1)..];

        return local.Length is > 0 and <= 128
            && path.Length <= 256
            && local
                .Split('.')
                .All(part => part.Length > 0
                    && char.IsAsciiLetter(part[0])
                    && part.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '$'))
            && (colon < 0
                || path[..colon]
                    .All(character => character is not ('\n' or '\r' or ' ') && character < 128));
    }
}
