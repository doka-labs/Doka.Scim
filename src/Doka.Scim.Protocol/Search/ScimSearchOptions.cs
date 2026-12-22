namespace Doka.Scim.Protocol.Search;

/// <summary>Effective search configuration of a trusted client binding.</summary>
[PublicAPI]
public sealed record ScimSearchOptions
{
    /// <summary>Method selected when neither cursor nor startIndex is provided.</summary>
    public ScimPaginationMethod? DefaultMethod { get; init; }

    /// <summary>Whether cursor paging is available.</summary>
    public bool AllowCursor { get; init; } = true;

    /// <summary>Emit previousCursor on eligible continuation pages. Forward-only clients can opt out.</summary>
    public bool AllowPreviousCursor { get; init; } = true;

    /// <summary>Whether offset paging is available.</summary>
    public bool AllowOffset { get; init; } = true;

    /// <summary>
    ///     Soft target for complete serialized search pages. Null disables the additional byte constraint.
    /// </summary>
    public int? PageByteTarget { get; init; } = 10 * 1024 * 1024;

    /// <summary>Accept the standard filter parameter for this binding.</summary>
    public bool AllowFilter { get; init; } = true;

    /// <summary>Accept explicit sortBy and sortOrder for this binding.</summary>
    public bool AllowSort { get; init; } = true;

    /// <summary>Default primary sort attribute. Unassigned uses the case-exact resource id.</summary>
    public string? DefaultSortBy { get; init; }

    /// <summary>Default primary direction when the client provides neither a path nor a direction.</summary>
    public bool DefaultSortDescending { get; init; }

    /// <summary>Filter complexity budgets.</summary>
    public ScimFilterLimits FilterLimits { get; init; } = new();

    /// <summary>
    ///     Accepts a comparison after a value path, such as <c>emails[type eq "work"].value eq "x"</c>. Only the
    ///     compatibility profile of the channel sets it.
    /// </summary>
    internal bool AcceptElementComparison { get; init; }

    /// <summary>Specific fields eligible for a negotiated body override.</summary>
    public IReadOnlySet<string> BodyPrecedenceFields { get; init; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Default page size when count is absent.</summary>
    public int DefaultPageSize { get; init; } = 100;

    /// <summary>
    ///     Optional hard limit on the complete authorized filtered result set. A wider query receives tooMany.
    /// </summary>
    public long? MaximumMatchingResources { get; init; }

    /// <summary>Largest accepted cursor or emitted offset page.</summary>
    public int MaximumPageSize { get; init; } = 1000;

    /// <summary>Lifetime of each new continuation. Its expiration must fit in the UTC timestamp range.</summary>
    public TimeSpan CursorLifetime
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(
                value.Ticks,
                DateTimeOffset.MaxValue.UtcTicks,
                nameof(value));

            field = value;
        }
    } = TimeSpan.FromMinutes(15);

    /// <summary>Allows equal repeated URL parameters for this client.</summary>
    public bool AllowIdenticalDuplicates { get; init; }

    /// <summary>Explicit preference when both methods are requested.</summary>
    public ScimPaginationMethod? MixedMethodPreference { get; init; }

    /// <summary>Requires an available total on cursor pages, including an explicitly qualified estimate.</summary>
    public bool RequireCursorTotal { get; init; }
}
