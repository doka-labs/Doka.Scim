namespace Doka.Scim.Protocol.Search;

internal static partial class ScimSearchCapabilities
{
    [LoggerMessage(
        4012,
        LogLevel.Error,
        "The service and resource search grant have no pagination method in common for resource type {ResourceType}.")]
    private static partial void NoCommonPagination(
        ILogger logger,
        string resourceType
    );

    [LoggerMessage(
        4015,
        LogLevel.Error,
        "The search grant resolved for resource type {ResourceType} names a default pagination method the service "
        + "configuration disables. Leave the default method unset or choose an enabled method.")]
    private static partial void DisabledDefault(
        ILogger logger,
        string resourceType
    );

    /// <summary>
    ///     Gets the effective options of a resource type under the service configuration, and logs why none exist.
    /// </summary>
    /// <param name="logger">Creates the logger of the event; called only when the options are unusable.</param>
    /// <param name="resourceType">The name of the resource type.</param>
    /// <param name="options">The search options of its grant.</param>
    /// <param name="service">The service configuration, or null.</param>
    internal static ScimSearchOptions? Effective(
        Func<ILogger> logger,
        string resourceType,
        ScimSearchOptions options,
        ScimServiceCapabilities? service
    )
    {
        var effective = Effective(options, service);
        if (DefaultIsDisabled(options, service))
        {
            DisabledDefault(logger(), resourceType);
        }
        else if (effective is null)
        {
            NoCommonPagination(logger(), resourceType);
        }

        return effective;
    }

    internal static ScimSearchOptions? Effective(
        ScimSearchOptions options,
        ScimServiceCapabilities? service
    )
    {
        ScimSearchRequest.ValidateOptions(options);
        if (service is null)
        {
            return options;
        }

        if (DefaultIsDisabled(options, service))
        {
            return null;
        }

        var pagination = service.Pagination;
        var maximum = Math.Min(options.MaximumPageSize, service.MaxPageSize);
        var cursor = options.AllowCursor && pagination?.Cursor != false;
        var offset = options.AllowOffset && pagination?.Index != false;
        if (!cursor
            && !offset)
        {
            return null;
        }

        var preferred = options.DefaultMethod switch
        {
            { } configured => configured,
            null when pagination?.DefaultPaginationMethod == ScimPaginationMethods.Cursor && cursor =>
                ScimPaginationMethod.Cursor,
            null when pagination?.DefaultPaginationMethod == ScimPaginationMethods.Index && offset =>
                ScimPaginationMethod.Offset,
            _ => (ScimPaginationMethod?)null,
        };

        return options with
        {
            AllowFilter = service.Filter && options.AllowFilter,
            AllowSort = service.Sort && options.AllowSort,
            AllowCursor = cursor,
            AllowOffset = offset,
            DefaultMethod = preferred,
            MaximumPageSize = maximum,
            DefaultPageSize = Math.Min(maximum, options.DefaultPageSize),
        };
    }

    // WHY: A default the host names on purpose must stay the default; when the service configuration disables that
    // method, answering with the other one would hide the contradiction from the operator.
    internal static bool DefaultIsDisabled(
        ScimSearchOptions options,
        ScimServiceCapabilities? service
    ) => options.DefaultMethod switch
    {
        ScimPaginationMethod.Cursor => options.AllowCursor && service?.Pagination?.Cursor == false,
        ScimPaginationMethod.Offset => options.AllowOffset && service?.Pagination?.Index == false,
        _ => false,
    };

    internal static ScimPaginationCapabilities? DescribePagination(
        List<ScimSearchOptions> options,
        ScimPaginationCapabilities? published,
        DateTimeOffset now
    )
    {
        if (options.Count == 0)
        {
            return published is null
                ? null
                : new ScimPaginationCapabilities(false, false, null, null, null, null);
        }

        var first = options[0];

        static string Method(
            ScimSearchOptions item
        ) => item.DefaultMethod == ScimPaginationMethod.Offset || !item.AllowCursor
            ? ScimPaginationMethods.Index
            : ScimPaginationMethods.Cursor;

        var method = Method(first);
        var lifetime = first.CursorLifetime;
        var seconds = lifetime.Ticks / TimeSpan.TicksPerSecond;

        return new ScimPaginationCapabilities(
            options.Any(item => item.AllowCursor),
            options.Any(item => item.AllowOffset),
            (published is null || published.DefaultPaginationMethod is not null)
            && options.All(item => Method(item) == method)
                ? method
                : null,
            (published is null || published.DefaultPageSize.HasValue)
            && options.All(item => item.DefaultPageSize == first.DefaultPageSize)
                ? first.DefaultPageSize
                : null,
            (published is null || published.MaxPageSize.HasValue)
            && options.All(item => item.MaximumPageSize == first.MaximumPageSize)
                ? first.MaximumPageSize
                : null,
            (published is null || published.CursorTimeoutSeconds.HasValue)
            && seconds is > 0 and <= int.MaxValue
            && lifetime.Ticks % TimeSpan.TicksPerSecond == 0
            && options.All(item => item.AllowCursor && item.CursorLifetime == lifetime)
            && ScimSearchCursors.CanIssueAt(now, lifetime)
                ? (int)seconds
                : null);
    }
}
