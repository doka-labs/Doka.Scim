namespace Doka.AspNetCore.Scim.Search;

/// <summary>Creates the loggers of search events the search core logs for the HTTP host.</summary>
internal static class ScimSearchLogCategory
{
    /// <summary>
    ///     Creates the logger for events of a search core type under the category hosts already filter on.
    /// </summary>
    /// <remarks>
    ///     WHY: These types logged from this namespace before the search ran in the protocol package; keeping their
    ///     category keeps the log filters and alerts of existing hosts working.
    /// </remarks>
    internal static ILogger Logger(
        IServiceProvider services,
        Type type
    ) => services
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger(typeof(ScimSearchLogCategory).Namespace + "." + type.Name);
}
