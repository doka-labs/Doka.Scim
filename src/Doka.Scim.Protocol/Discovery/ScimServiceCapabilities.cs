namespace Doka.Scim.Protocol.Discovery;

/// <summary>A snapshot of the executable operations and public metadata in the granted service context.</summary>
/// <remarks>
///     Every function is active unless the host switches it off: an omitted argument never disables a function.
///     Pass <see langword="false" /> for a function, or zero for a Bulk limit, to switch it off.
/// </remarks>
[PublicAPI]
public sealed partial class ScimServiceCapabilities
{
    internal const int DefaultBulkMaxOperations = 1000;
    internal const int DefaultBulkMaxPayloadSize = 10485760;
    private readonly int? _bulkMaxOperations;
    private readonly int? _bulkMaxPayloadSize;
    private readonly ImmutableArray<string> _eventUris;
    private readonly ImmutableArray<ScimAuthenticationScheme> _schemes;

    /// <summary>
    ///     Creates a descriptor from the accepted authentication schemes, explicit opt-outs and request limits.
    /// </summary>
    /// <param name="authenticationSchemes">The authentication schemes the host accepts.</param>
    /// <param name="patch">Pass <see langword="false" /> to switch PATCH off.</param>
    /// <param name="filter">Pass <see langword="false" /> to switch explicit filters off.</param>
    /// <param name="sort">Pass <see langword="false" /> to switch explicit sorting off.</param>
    /// <param name="changePassword">Pass <see langword="false" /> to switch User password assignment off.</param>
    /// <param name="etag">
    ///     Pass <see langword="false" /> when the described resource service issues no entity tags. A provider
    ///     that serves the resource routes itself publishes what those routes execute.
    /// </param>
    /// <param name="maxPageSize">The service-level upper bound for a released search page.</param>
    /// <param name="bulkMaxOperations">
    ///     The operation limit of a Bulk request. Omit it to keep the host or product limit of 1000; pass zero to
    ///     switch Bulk off.
    /// </param>
    /// <param name="bulkMaxPayloadSize">
    ///     The byte limit of a Bulk request. Omit it to keep the host or product limit of 10485760; pass zero to
    ///     switch Bulk off.
    /// </param>
    /// <param name="pagination">Pagination modes available on this binding and optional discovery details.</param>
    /// <param name="asyncRequest">The asynchronous request mode of this binding, if it differs from the host.</param>
    /// <param name="eventUris">The security event identifiers this binding can deliver.</param>
    /// <param name="documentation">A reference to the human-readable service documentation.</param>
    /// <exception cref="ArgumentException">
    ///     The schemes are empty or incomplete, one Bulk limit is zero while the other is positive, or the
    ///     pagination, asynchronous mode, event identifiers or documentation reference are invalid.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit is negative or the page bound is not positive.</exception>
    public ScimServiceCapabilities(
        IEnumerable<ScimAuthenticationScheme> authenticationSchemes,
        bool patch = true,
        bool filter = true,
        bool sort = true,
        bool changePassword = true,
        bool etag = true,
        int maxPageSize = 1000,
        int? bulkMaxOperations = null,
        int? bulkMaxPayloadSize = null,
        ScimPaginationCapabilities? pagination = null,
        string? asyncRequest = null,
        IEnumerable<string>? eventUris = null,
        Uri? documentation = null
    )
    {
        ArgumentNullException.ThrowIfNull(authenticationSchemes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPageSize);
        ValidateBulkLimits(bulkMaxOperations, bulkMaxPayloadSize);
        _schemes = [.. authenticationSchemes];
        ValidateSchemes(_schemes, documentation);
        ValidatePagination(pagination, maxPageSize);
        asyncRequest = asyncRequest?.ToLowerInvariant();
        if (asyncRequest is not (null
            or ScimAsyncRequestModes.Long
            or ScimAsyncRequestModes.Request
            or ScimAsyncRequestModes.None))
        {
            throw new ArgumentException("Unknown asynchronous request mode.", nameof(asyncRequest));
        }

        _eventUris = eventUris is null
            ? []
            : [.. eventUris];

        ValidateEventUris(_eventUris);
        Patch = patch;
        Filter = filter;
        Sort = sort;
        ChangePassword = changePassword;
        Etag = etag;
        MaxPageSize = maxPageSize;
        Bulk = bulkMaxOperations != 0 && bulkMaxPayloadSize != 0;
        _bulkMaxOperations = bulkMaxOperations;
        _bulkMaxPayloadSize = bulkMaxPayloadSize;
        Pagination = pagination;
        AsyncRequest = asyncRequest;
        Documentation = documentation;
    }

    /// <summary>Whether this service context executes PATCH.</summary>
    public bool Patch { get; }

    /// <summary>Whether this service context executes explicit filters.</summary>
    public bool Filter { get; }

    /// <summary>Whether this service context executes explicit sort parameters.</summary>
    public bool Sort { get; }

    /// <summary>Whether this service context accepts User password assignments.</summary>
    public bool ChangePassword { get; }

    /// <summary>Whether this service context supports the authenticated subject alias.</summary>
    public bool Me { get; init; } = true;

    private bool Etag { get; }

    /// <summary>The service-level upper bound for a released search page.</summary>
    public int MaxPageSize { get; }

    /// <summary>Whether this service context executes Bulk requests. A zero Bulk limit switches it off.</summary>
    public bool Bulk { get; }

    /// <summary>
    ///     Maximum operations of a Bulk request: the supplied limit, 1000 when omitted, zero when Bulk is off.
    /// </summary>
    public int BulkMaxOperations => Bulk
        ? _bulkMaxOperations ?? DefaultBulkMaxOperations
        : 0;

    /// <summary>
    ///     Maximum bytes of a Bulk request: the supplied limit, 10485760 when omitted, zero when Bulk is off.
    /// </summary>
    public int BulkMaxPayloadSize => Bulk
        ? _bulkMaxPayloadSize ?? DefaultBulkMaxPayloadSize
        : 0;

    /// <summary>Pagination modes available on this binding and optional discovery details.</summary>
    public ScimPaginationCapabilities? Pagination { get; }

    /// <summary>The advertised asynchronous request mode, if declared.</summary>
    public string? AsyncRequest { get; }

    private Uri? Documentation { get; }

    private static void ValidateBulkLimits(
        int? bulkMaxOperations,
        int? bulkMaxPayloadSize
    )
    {
        if (bulkMaxOperations is { } operationLimit)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(operationLimit);
        }

        if (bulkMaxPayloadSize is { } payloadLimit)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(payloadLimit);
        }

        if ((bulkMaxOperations > 0 && bulkMaxPayloadSize == 0)
            || (bulkMaxOperations == 0 && bulkMaxPayloadSize > 0))
        {
            throw new ArgumentException(
                "A zero Bulk limit switches Bulk off and cannot be combined with a positive limit.",
                nameof(bulkMaxOperations));
        }
    }

    private static void ValidateSchemes(
        ImmutableArray<ScimAuthenticationScheme> authenticationSchemes,
        Uri? documentation
    )
    {
        if (authenticationSchemes.IsEmpty

            // WHY: Hosts compiled without nullable analysis can pass null entries; the guard rejects them here.
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            || authenticationSchemes.Any(scheme => scheme is null
                || string.IsNullOrWhiteSpace(scheme.Type)
                || string.IsNullOrWhiteSpace(scheme.Name)
                || string.IsNullOrWhiteSpace(scheme.Description))
            || authenticationSchemes.Count(scheme => scheme.Primary) > 1)
        {
            throw new ArgumentException(
                "Supply accepted authentication mechanisms with their type, name and description.",
                nameof(authenticationSchemes));
        }

        ValidateHelpReference(documentation, nameof(documentation));
        foreach (var scheme in authenticationSchemes)
        {
            ValidateHelpReference(scheme.Specification, nameof(authenticationSchemes));
            ValidateHelpReference(scheme.Documentation, nameof(authenticationSchemes));
        }
    }

    private static void ValidatePagination(
        ScimPaginationCapabilities? pagination,
        int maxPageSize
    )
    {
        if (pagination is not null
            && (pagination.DefaultPaginationMethod is not (null
                    or ScimPaginationMethods.Cursor
                    or ScimPaginationMethods.Index)
                || pagination is { DefaultPaginationMethod: ScimPaginationMethods.Cursor, Cursor: false }
                || pagination is { DefaultPaginationMethod: ScimPaginationMethods.Index, Index: false }
                || pagination.CursorTimeoutSeconds is <= 0
                || pagination is { Cursor: false, CursorTimeoutSeconds: not null }
                || pagination.DefaultPageSize is <= 0
                || pagination.DefaultPageSize > maxPageSize
                || (pagination.MaxPageSize.HasValue && pagination.MaxPageSize != maxPageSize)))
        {
            throw new ArgumentException(
                "Advertised pagination details must match the effective methods and limits.",
                nameof(pagination));
        }
    }

    private static void ValidateEventUris(
        ImmutableArray<string> eventUris
    )
    {
        if (eventUris.Any(value => !Uri.IsWellFormedUriString(value, UriKind.Absolute))
            || eventUris
                .Distinct(StringComparer.Ordinal)
                .Count()
            != eventUris.Length)
        {
            throw new ArgumentException("Event identifiers must be distinct absolute URIs.", nameof(eventUris));
        }
    }

    internal (int Operations, int Bytes) BulkLimits(
        int hostOperations,
        int hostBytes
    ) => Bulk
        ? (Math.Min(hostOperations, _bulkMaxOperations ?? hostOperations),
            Math.Min(hostBytes, _bulkMaxPayloadSize ?? hostBytes))
        : (0, 0);

    private static void ValidateHelpReference(
        Uri? value,
        string parameter
    )
    {
        if (value is not null
            && (!ScimReferenceUri.TryParse(value.OriginalString, out var reference)
                || !ScimReferenceUri.IsHttpTarget(reference)))
        {
            throw new ArgumentException("Expected a documentation reference to an HTTP or HTTPS resource.", parameter);
        }
    }

    private static string HelpUrl(
        Uri location,
        Uri reference
    )
    {
        if (!location.IsAbsoluteUri
            || location.Scheme is not ("http" or "https")
            || !ScimReferenceUri.TryParse(reference.OriginalString, out var parsed)
            || !Uri.TryCreate(new Uri(location, "."), parsed, out var address)
            || address.Scheme is not ("http" or "https")
            || address.Host.Length == 0)
        {
            throw new ArgumentException(
                "Expected an HTTP-addressable documentation reference at the service root.",
                nameof(location));
        }

        return parsed.IsAbsoluteUri
            ? parsed.OriginalString
            : address.AbsoluteUri;
    }

    /// <summary>Produces a fresh public ServiceProviderConfig representation for the trusted location.</summary>
    public JsonObject ToDocument(
        Uri location
    )
    {
        ArgumentNullException.ThrowIfNull(location);

        return ToDocument(location, static _ => true);
    }

    /// <summary>Produces the authorized configuration with field-level release of documentation references.</summary>
    public JsonObject ToDocument(
        Uri location,
        Func<string, bool> canReadReference
    )
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(canReadReference);

        return BuildDocument(
            location,
            path => path is not (ScimAttributeNames.DocumentationUri
                    or ScimAttributePaths.AuthenticationSchemesSpecUri
                    or ScimAttributePaths.AuthenticationSchemesDocumentationUri)
                || canReadReference(path),
            AsyncRequest,
            Etag,
            Documentation);
    }
}
