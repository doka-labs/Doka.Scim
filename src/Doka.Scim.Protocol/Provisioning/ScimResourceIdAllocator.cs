namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Allocates permanent candidate identifiers using the trusted inventory and resource type.</summary>
[PublicAPI]
public sealed class ScimResourceIdAllocator
{
    private readonly Func<string, string, bool>? _allowOpaqueEndpointApp;
    private readonly Func<string, string, string, string> _generate;

    /// <summary>
    ///     Uses the supplied provider-side generator and optional per-inventory standalone EndpointApp policy.
    /// </summary>
    public ScimResourceIdAllocator(
        Func<string, string, string, string> generate,
        Func<string, string, bool>? allowOpaqueEndpointApp = null
    )
    {
        _generate = generate ?? throw new ArgumentNullException(nameof(generate));
        _allowOpaqueEndpointApp = allowOpaqueEndpointApp;
    }

    /// <summary>Gets the default UUIDv4 generator for every resource type.</summary>
    public static ScimResourceIdAllocator Default { get; } = new((_, _, _) => CreateUuidV4());

    /// <summary>
    ///     Creates a scoped UUID generator for all resource types, including a host that supplies UUIDv7 values.
    /// </summary>
    public static ScimResourceIdAllocator FromUuids(
        Func<string, string, string, Guid> generate
    )
    {
        ArgumentNullException.ThrowIfNull(generate);

        return new ScimResourceIdAllocator((tenant, source, resourceType) =>
        {
            var id = generate(tenant, source, resourceType)
                .ToString("D");

            RequireUuid(id);

            return id;
        });
    }

    // WHY: On every supported platform the 122 random bits come from the operating system's secure source, so one
    // identifier does not help to guess another.
    // https://learn.microsoft.com/dotnet/api/system.guid.newguid#remarks
    internal static string CreateUuidV4() => Guid
        .NewGuid()
        .ToString("D");

    /// <summary>
    ///     Produces a candidate for an authorized first allocation. The store enforces permanent uniqueness at commit.
    /// </summary>
    public string Allocate(
        string tenant,
        string source,
        string resourceType
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceType);
        string id;
        try
        {
            id = _generate(tenant, source, resourceType);
        }

        // WHY: Catch-all boundary around a host callback: any host failure becomes the documented SCIM error
        // without host detail, while cancellation and out-of-memory keep their identity.
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            throw Invalid();
        }

        Validate(tenant, source, resourceType, id);

        return id;
    }

    internal static bool IsAddressable(
        [NotNullWhen(true)] string? id
    ) => id is not null && ScimResourceIdentifier.IsAddressable(id) && !id.Contains('\\') && !IsSearchSegment(id);

    // WHY: The path extension "/.search" turns a POST to a resource endpoint into a query, and route matching
    // ignores case. A resource with that identifier would share its address with the query endpoint.
    // https://www.rfc-editor.org/rfc/rfc7644#section-3.4.3
    private static bool IsSearchSegment(
        string id
    ) => id.Equals(".search", StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks an intended identity at first reservation without rewriting its spelling.</summary>
    public void Validate(
        string tenant,
        string source,
        string resourceType,
        string id
    )
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(id);
        if (!IsAddressable(id))
        {
            throw Invalid();
        }

        if (resourceType != ScimDeviceSchemas.EndpointApp.Name)
        {
            return;
        }

        bool opaque;
        try
        {
            opaque = _allowOpaqueEndpointApp?.Invoke(tenant, source) ?? false;
        }

        // WHY: Catch-all boundary around a host callback: any host failure becomes the documented SCIM error
        // without host detail, while cancellation and out-of-memory keep their identity.
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            throw Invalid();
        }

        if (!opaque)
        {
            RequireUuid(id);
        }
    }

    private static void RequireUuid(
        string id
    )
    {
        if (id.Length != 36
            || !Guid.TryParseExact(id, "D", out var uuid)
            || !string.Equals(id, uuid.ToString("D"), StringComparison.Ordinal)
            || id[14] is < '1' or > '8'
            || id[19] is not ('8' or '9' or 'a' or 'b'))
        {
            throw Invalid();
        }
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.InternalServerError,
        null,
        "The configured identity generator did not supply an admissible resource identifier.");
}
