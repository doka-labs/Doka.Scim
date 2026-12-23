namespace Doka.Scim.Protocol.Conditions;

/// <summary>Request conditions captured once and evaluated against the current authorized representation.</summary>
[PublicAPI]
public sealed class ScimHttpPreconditions
{
    private ScimHttpPreconditions(
        ScimConditionFields fields,
        TimeProvider clock
    )
    {
        IfMatch = ParseTags(fields.IfMatch);
        IfNoneMatch = ParseTags(fields.IfNoneMatch);
        var now = clock.GetUtcNow();
        IfUnmodifiedSince = ScimHttpDate.Parse(fields.IfUnmodifiedSince, now);
        IfModifiedSince = ScimHttpDate.Parse(fields.IfModifiedSince, now);
    }

    private ScimEntityTagCondition? IfMatch { get; }
    private ScimEntityTagCondition? IfNoneMatch { get; }
    private DateTimeOffset? IfUnmodifiedSince { get; }
    private DateTimeOffset? IfModifiedSince { get; }

    internal bool CanConfirm => IfMatch is not null || IfUnmodifiedSince.HasValue;

    internal bool CanConfirmFailure(
        bool exists,
        string? tag
    ) => CanConfirm && IfNoneMatch?.MatchesWeak(exists, tag) != true;

    /// <summary>
    ///     Captures the fields for a representation-selecting target after the host's normal request checks.
    /// </summary>
    /// <param name="fields">The raw field lines of the request conditions.</param>
    /// <param name="clock">The clock that dates two-digit years and the current time of date conditions.</param>
    public static ScimHttpPreconditions Parse(
        ScimConditionFields fields,
        TimeProvider clock
    )
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(clock);

        return new ScimHttpPreconditions(fields, clock);
    }

    /// <summary>Gets whether a write of the method must name an entity tag when the access requires If-Match.</summary>
    /// <remarks>WHY: A POST creates a resource that has no entity tag yet, so it can name none.</remarks>
    internal static bool RequiresIfMatch(
        bool required,
        string method
    ) => required && method != ScimHttpMethods.Post;

    /// <summary>Returns the conditional status (304, 412, or 428) or null to proceed.</summary>
    /// <remarks>
    ///     For mutations, evaluate inside the same concurrency guard as the write. Supply a representation-specific
    ///     last-modified time only when all changes to that representation are covered.
    /// </remarks>
    public int? Evaluate(
        string method,
        bool exists,
        string? currentTag,
        DateTimeOffset? lastModified,
        bool requireIfMatch = false
    )
    {
        ArgumentNullException.ThrowIfNull(method);

        var read = method is ScimHttpMethods.Get or ScimHttpMethods.Head;

        // WHY: The wildcard only asks whether the resource exists; it proves no version the client has read.
        // https://www.rfc-editor.org/rfc/rfc9110#section-13.1.1
        if (requireIfMatch
            && !read
            && IfMatch is null or { IsWildcard: true })
        {
            return ScimHttpStatusCodes.PreconditionRequired;
        }

        var timestamp = exists
            ? lastModified?.ToUnixTimeSeconds()
            : null;

        // WHY: The branch spells out that If-Match takes precedence over If-Unmodified-Since; a merged
        // null-coalescing form would hide that order behind a lifted negation.
        // ReSharper disable once MergeConditionalExpression
        if (IfMatch is not null
            ? !IfMatch.MatchesStrong(exists, currentTag)
            : timestamp > IfUnmodifiedSince?.ToUnixTimeSeconds())
        {
            return ScimHttpStatusCodes.PreconditionFailed;
        }

        if (IfNoneMatch is not null)
        {
            if (!IfNoneMatch.MatchesWeak(exists, currentTag))
            {
                return null;
            }

            return read
                ? ScimHttpStatusCodes.NotModified
                : ScimHttpStatusCodes.PreconditionFailed;
        }

        return read && timestamp <= IfModifiedSince?.ToUnixTimeSeconds()
            ? ScimHttpStatusCodes.NotModified
            : null;
    }

    /// <summary>
    ///     Evaluates the conditions of a GET or HEAD on a collection: true answers 304, false answers the collection,
    ///     and a failed condition throws 412.
    /// </summary>
    /// <remarks>
    ///     WHY: A collection always has a representation, but the provider sends neither an entity tag nor a
    ///     modification time for it. A wildcard therefore matches, and no listed tag does.
    ///     https://www.rfc-editor.org/rfc/rfc9110#section-13.1.1
    /// </remarks>
    internal static bool IsCollectionNotModified(
        ScimConditionFields fields,
        TimeProvider clock,
        string method
    ) => Parse(fields, clock)
            .Evaluate(method, true, null, null) switch
        {
            null => false,
            ScimHttpStatusCodes.NotModified => true,
            { } status => throw new ScimProtocolException(status, null, "A request precondition was not met."),
        };

    private static ScimEntityTagCondition? ParseTags(
        IReadOnlyList<string?>? lines
    ) => lines is null
        ? null
        : ScimEntityTagCondition.ParseHeader(lines);
}
