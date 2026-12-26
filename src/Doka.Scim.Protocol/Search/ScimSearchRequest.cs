namespace Doka.Scim.Protocol.Search;

/// <summary>Normalized search parameters and their immutable continuation fingerprint.</summary>
[PublicAPI]
public sealed partial class ScimSearchRequest
{
    private static readonly FrozenSet<string> s_names = new[]
    {
        ScimMessageMembers.Attributes,
        ScimMessageMembers.ExcludedAttributes,
        ScimMessageMembers.Filter,
        ScimMessageMembers.SortBy,
        ScimMessageMembers.SortOrder,
        ScimMessageMembers.StartIndex,
        ScimMessageMembers.Count,
        ScimMessageMembers.Cursor,
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private ScimSearchRequest(
        Dictionary<string, string[]> fields,
        ScimSearchOptions options,
        SortedDictionary<string, string[]?> bodyOrigins,
        SortedDictionary<string, string[]> duplicates,
        bool invalidCountType,
        bool deferCount,
        ScimFilter? overriddenUriFilter
    )
    {
        ValidateOptions(options);
        Cursor = Scalar(fields, ScimMessageMembers.Cursor);
        var rawStart = Scalar(fields, ScimMessageMembers.StartIndex);
        var rawCount = Scalar(fields, ScimMessageMembers.Count);
        Method = SelectMethod(options, Cursor is not null, rawStart is not null);
        if (Cursor is not null)
        {
            ValidateCursor(Cursor);
        }

        var requestedStart = rawStart is null
            ? BigInteger.One
            : Integer(rawStart);

        var requestedCount = RequestedCount(rawCount, invalidCountType, options, Cursor, out var invalidCount);
        InvalidCount = invalidCount;
        if (InvalidCount && (!deferCount || string.IsNullOrEmpty(Cursor)))
        {
            throw CountError();
        }

        StartIndex = BigInteger.Max(BigInteger.One, requestedStart);
        Count = (int)BigInteger.Clamp(requestedCount, BigInteger.Zero, options.MaximumPageSize);
        Attributes = fields.TryGetValue(ScimMessageMembers.Attributes, out var included)
            ? Array.AsReadOnly(included)
            : null;

        ExcludedAttributes = fields.TryGetValue(ScimMessageMembers.ExcludedAttributes, out var excluded)
            ? Array.AsReadOnly(excluded)
            : null;

        ValidateCapabilities(fields, options, Attributes is not null && ExcludedAttributes is not null);
        var requestedSortBy = Scalar(fields, ScimMessageMembers.SortBy);
        SortBy = requestedSortBy ?? options.DefaultSortBy;
        Descending = Scalar(fields, ScimMessageMembers.SortOrder) is { } order
            ? ParseDescending(order)
            : requestedSortBy is null && options.DefaultSortDescending;

        OverriddenUriFilter = overriddenUriFilter;
        if (Scalar(fields, ScimMessageMembers.Filter) is { } text)
        {
            Filter = ParseFilter(text, options);
        }

        fields.Remove(ScimMessageMembers.Cursor);
        if (rawStart is not null)
        {
            fields[ScimMessageMembers.StartIndex] = [requestedStart.ToString(CultureInfo.InvariantCulture)];
        }

        CountBinding = rawCount is null
            ? "absent"
            : requestedCount.ToString(CultureInfo.InvariantCulture);

        MergedDuplicateFields = duplicates.Keys.ToArray();
        BodyPrecedenceFields = bodyOrigins
            .Where(origin => origin.Value is not null)
            .Select(origin => origin.Key)
            .ToArray();

        CountFromBody = bodyOrigins.Remove(ScimMessageMembers.Count, out var shadowedCount);
        fields.Remove(ScimMessageMembers.Count);
        ContinuationFingerprint = ContinuationDigest(fields, bodyOrigins, duplicates, shadowedCount);
    }

    /// <summary>Effective pagination method.</summary>
    public ScimPaginationMethod Method { get; }

    /// <summary>Effective one-based position.</summary>
    public BigInteger StartIndex { get; }

    /// <summary>Normalized maximum rows.</summary>
    public int Count { get; }

    /// <summary>Cursor supplied by the caller.</summary>
    public string? Cursor { get; }

    /// <summary>Parsed optional filter.</summary>
    public ScimFilter? Filter { get; private set; }

    internal ScimFilter? OverriddenUriFilter { get; private set; }

    /// <summary>Single-valued URL fields whose identical repetitions were merged under the client exception.</summary>
    internal IReadOnlyList<string> MergedDuplicateFields { get; }

    /// <summary>Fields whose body value replaced a URL value under the client exception.</summary>
    internal IReadOnlyList<string> BodyPrecedenceFields { get; }

    /// <summary>Path of the attribute to sort by, or null for the default order.</summary>
    public string? SortBy { get; private set; }

    /// <summary>Whether <c>sortOrder</c> is <c>descending</c>; ascending is the default.</summary>
    public bool Descending { get; }

    /// <summary>Paths of the attributes to return, or null when the client named none.</summary>
    public IReadOnlyList<string>? Attributes { get; private set; }

    /// <summary>Paths of the attributes to leave out, or null when the client named none.</summary>
    public IReadOnlyList<string>? ExcludedAttributes { get; private set; }

    /// <summary>
    ///     Digest of the continuation parameters and transport agreements independent of the effective count.
    /// </summary>
    public string ContinuationFingerprint { get; private set; }

    /// <summary>Canonical requested integer or the distinct marker for an omitted count.</summary>
    public string CountBinding { get; }

    /// <summary>Whether the effective count was supplied by the POST document.</summary>
    public bool CountFromBody { get; }

    /// <summary>Whether HTTP continuation processing must reject the count after validating the cursor.</summary>
    public bool InvalidCount { get; }

    /// <summary>
    ///     Returns a copy whose filters, attribute lists and sort path are mapped, for client agreements that name
    ///     attributes by other members. The continuation digest keeps the paths as the client sent them;
    /// <see cref="BindAgreement" /> adds the agreement that mapped them.
    /// </summary>
    internal ScimSearchRequest Remap(
        Func<ScimFilter, ScimFilter> filter,
        Func<string, string> include,
        Func<string, string> exclude,
        Func<string, string> sort
    )
    {
        var copy = (ScimSearchRequest)MemberwiseClone();
        copy.Filter = Filter is null
            ? null
            : filter(Filter);

        copy.OverriddenUriFilter = OverriddenUriFilter is null
            ? null
            : filter(OverriddenUriFilter);

        copy.Attributes = Attributes
            ?.Select(include)
            .ToArray();

        copy.ExcludedAttributes = ExcludedAttributes
            ?.Select(exclude)
            .ToArray();

        copy.SortBy = SortBy is null
            ? null
            : sort(SortBy);

        return copy;
    }

    /// <summary>
    ///     Returns a copy in which every comparison of a hidden attribute evaluates false and a sort by a hidden
    ///     attribute is dropped, as RFC 7644 section 3.4.2.2 treats an attribute the service does not define.
    /// </summary>
    internal ScimSearchRequest WithoutHidden(
        Func<ScimFilterPath, bool> isHidden
    )
    {
        var copy = (ScimSearchRequest)MemberwiseClone();
        copy.Filter = Filter is null
            ? null
            : ScimHiddenFilter.Rewrite(Filter, isHidden);

        copy.OverriddenUriFilter = OverriddenUriFilter is null
            ? null
            : ScimHiddenFilter.Rewrite(OverriddenUriFilter, isHidden);

        if (SortBy is { } sort
            && ScimFilterParser.TryParsePath(sort, out var path)
            && isHidden(path))
        {
            copy.SortBy = null;
        }

        return copy;
    }

    /// <summary>Returns a copy whose continuation digest also binds the rules of an agreement that mapped it.</summary>
    /// <remarks>
    ///     WHY: A cursor continues one query. When the rules change between two pages, the same request text maps to
    ///     another query, so the cursor of the earlier one must not continue it.
    /// </remarks>
    internal ScimSearchRequest BindAgreement(
        string rules
    )
    {
        var copy = (ScimSearchRequest)MemberwiseClone();
        copy.ContinuationFingerprint = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(ContinuationFingerprint + "\n" + rules)));

        return copy;
    }

    internal static void ValidateOptions(
        ScimSearchOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options.FilterLimits);
        if ((options.DefaultSortBy is { } defaultPath && !ScimFilterParser.TryParsePath(defaultPath, out _))
            || options.PageByteTarget is <= 0
            || options.DefaultPageSize <= 0
            || options.MaximumPageSize < options.DefaultPageSize
            || options.CursorLifetime <= TimeSpan.Zero
            || options.MaximumMatchingResources is <= 0
            || options is { AllowCursor: false, AllowOffset: false }
            || (options.DefaultMethod is { } method
                && (!Enum.IsDefined(method)
                    || (method == ScimPaginationMethod.Cursor
                        ? !options.AllowCursor
                        : !options.AllowOffset)))
            || (options.MixedMethodPreference is { } pref && !Enum.IsDefined(pref)))
        {
            throw new ArgumentException("Inconsistent pagination settings.", nameof(options));
        }
    }

    /// <summary>Parses decoded query parameters and optionally a complete UTF-8 SearchRequest.</summary>
    public static ScimSearchRequest Parse(
        IEnumerable<KeyValuePair<string, string>> query,
        ReadOnlyMemory<byte>? body = null,
        ScimSearchOptions? options = null
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        return ParseCore(query, body, options, 64, false);
    }

    /// <summary>
    ///     Parses query parameters and a complete POST search body under the host's container depth limit.
    /// </summary>
    public static ScimSearchRequest ParseBody(
        IEnumerable<KeyValuePair<string, string>> query,
        ReadOnlyMemory<byte> body,
        int maxDepth,
        ScimSearchOptions? options = null
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        return ParseCore(query, body, options, maxDepth, false);
    }

    /// <summary>
    ///     Parses HTTP search parameters, deferring a continuation count error until its issuer and access context are
    ///     authenticated.
    /// </summary>
    public static ScimSearchRequest ParseHttp(
        IEnumerable<KeyValuePair<string, string>> query,
        ReadOnlyMemory<byte>? body,
        ScimSearchOptions options,
        int maxDepth
    )
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(options);

        return ParseCore(query, body, options, maxDepth, true);
    }

    internal static ScimSearchRequest ParseHttp(
        IEnumerable<KeyValuePair<string, string>> query,
        ReadOnlyMemory<byte>? body,
        ScimSearchOptions options,
        int maxDepth,
        Func<string, string[], string[]> readProjection
    ) => ParseCore(query, body, options, maxDepth, true, readProjection);

    private static void ValidateCursor(
        string cursor
    )
    {
        foreach (var character in cursor)
        {
            if (!ScimReferenceUri.IsUnreserved(character))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidCursor,
                    "The continuation is invalid.");
            }
        }
    }

    private static ScimProtocolException CountError() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidCount,
        "The requested cursor count is invalid.");

    private static ScimProtocolException Error(
        string detail
    ) => new(ScimHttpStatusCodes.BadRequest, null, detail);

    private static bool ParseDescending(
        string text
    )
    {
        if (text.Equals(ScimSortOrders.Descending, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text.Equals(ScimSortOrders.Ascending, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        throw Error("The requested sort order is invalid.");
    }

    private static ScimFilter ParseFilter(
        string text,
        ScimSearchOptions options
    )
    {
        var limits = options.FilterLimits;
        if (ScimFilterParser.TryParse(text, limits, options.AcceptElementComparison, out var filter, out var error))
        {
            return filter;
        }

        limits.ThrowIfExceeded(error);
        throw new ScimProtocolException(
            ScimHttpStatusCodes.BadRequest,
            ScimErrorKeywords.InvalidFilter,
            "The search filter is invalid.");
    }

    internal static string[] SplitProjection(
        IEnumerable<string> values
    ) => values
        .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static bool IsList(
        string name
    ) => name is ScimMessageMembers.Attributes or ScimMessageMembers.ExcludedAttributes;

    private static string ReadString(
        JsonElement element
    ) => element.ValueKind == JsonValueKind.String
        ? element.GetRequiredString()
        : throw Error("Expected a search string.");

    private static BigInteger Integer(
        string text
    ) => TryInteger(text, out var value)
        ? value
        : throw Error("Expected an integer search value.");

    private static bool TryInteger(
        string text,
        out BigInteger value
    ) => BigInteger.TryParse(text.AsSpan(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
        && text.Length != 0
        && text[^1] is >= '0' and <= '9';

    private static string? Scalar(
        Dictionary<string, string[]> fields,
        string name
    ) => fields.TryGetValue(name, out var value)
        ? value[0]
        : null;

    private static ScimPaginationMethod SelectMethod(
        ScimSearchOptions options,
        bool cursor,
        bool offset
    )
    {
        var method = (cursor, offset) switch
        {
            (true, true) => options.MixedMethodPreference ?? throw Error("Conflicting pagination selectors."),
            (true, false) => ScimPaginationMethod.Cursor,
            (false, true) => ScimPaginationMethod.Offset,
            _ when !options.AllowCursor => ScimPaginationMethod.Offset,
            _ when !options.AllowOffset => ScimPaginationMethod.Cursor,
            _ => options.DefaultMethod ?? ScimPaginationMethod.Cursor,
        };

        if (method == ScimPaginationMethod.Cursor
            ? !options.AllowCursor
            : !options.AllowOffset)
        {
            throw Error("The requested pagination method is unavailable.");
        }

        return method;
    }

    /// <summary>Reads the requested page size and reports whether it is invalid for a cursor request.</summary>
    /// <remarks>
    ///     RFC 9865 invokes its additions, invalidCount among them, through the cursor parameter. A request without
    ///     it, also one the provider pages by cursor by default, keeps the count rule of RFC 7644 section 3.4.2.4:
    ///     the provider returns at most the requested number and may return fewer. A count above the maximum is
    ///     invalid only on a first page that names the cursor parameter; a continuation compares its count with the
    ///     binding of its first page.
    ///     https://www.rfc-editor.org/rfc/rfc9865#section-1
    ///     https://www.rfc-editor.org/rfc/rfc7644#section-3.4.2.4
    /// </remarks>
    private static BigInteger RequestedCount(
        string? rawCount,
        bool invalidCountType,
        ScimSearchOptions options,
        string? cursor,
        out bool invalid
    )
    {
        invalid = false;
        BigInteger requestedCount = options.DefaultPageSize;
        if (rawCount is not null
            && (invalidCountType || !TryInteger(rawCount, out requestedCount)))
        {
            if (cursor is null)
            {
                throw Error("Expected an integer search value.");
            }

            invalid = true;
        }

        if (cursor is { Length: 0 }
            && requestedCount > options.MaximumPageSize)
        {
            invalid = true;
        }

        return requestedCount;
    }

    private static void ValidateCapabilities(
        Dictionary<string, string[]> fields,
        ScimSearchOptions options,
        bool conflictingProjections
    )
    {
        if (conflictingProjections)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "Conflicting attribute projections.");
        }

        if (!options.AllowFilter
            && fields.ContainsKey(ScimMessageMembers.Filter))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "Filtering is disabled for this connection.");
        }

        if (!options.AllowSort
            && (fields.ContainsKey(ScimMessageMembers.SortBy) || fields.ContainsKey(ScimMessageMembers.SortOrder)))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "Sorting is disabled for this connection.");
        }
    }

    // WHY: The anonymous member names are part of the digested JSON, so the parameter names must stay as they are.
    private static string ContinuationDigest(
        Dictionary<string, string[]> fields,
        SortedDictionary<string, string[]?> bodyOrigins,
        SortedDictionary<string, string[]> duplicates,
        string[]? shadowedCount
    ) => Convert.ToHexString(
        SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    fields = fields.OrderBy(pair => pair.Key, StringComparer.Ordinal),
                    bodyOrigins,
                    duplicates,
                    shadowedCount,
                })));
}
