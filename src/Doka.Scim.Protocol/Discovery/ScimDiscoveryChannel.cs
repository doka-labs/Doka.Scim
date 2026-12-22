namespace Doka.Scim.Protocol.Discovery;

/// <summary>
///     What a hosting channel passes to the service configuration: the features its routes were mapped with and its
///     server limits.
/// </summary>
/// <param name="Logger">Gets the logger of discovery diagnostics; called where a diagnostic is reported.</param>
/// <param name="AsyncAccepted">Whether the mapped routes accept asynchronous requests, or null when unknown.</param>
/// <param name="ResourceValidators">Whether the mapped item routes evaluate entity tags, or null when unknown.</param>
/// <param name="ServesResourceItems">Gets whether item routes are mapped beside discovery; called when needed.</param>
/// <param name="BulkServerLimit">Gets the server body limit of the Bulk route, or null; called when needed.</param>
/// <param name="SearchLogger">
///     Creates the logger for search events of the given type; called only when one is logged. Null logs under the
///     category of that type.
/// </param>
/// <param name="HelpPage">Whether the generated help page is mapped beside the service configuration.</param>
internal sealed record ScimDiscoveryChannel(
    Func<ILogger> Logger,
    bool? AsyncAccepted,
    bool? ResourceValidators,
    Func<bool> ServesResourceItems,
    Func<long?> BulkServerLimit,
    Func<Type, ILogger>? SearchLogger,
    bool HelpPage = false
);
