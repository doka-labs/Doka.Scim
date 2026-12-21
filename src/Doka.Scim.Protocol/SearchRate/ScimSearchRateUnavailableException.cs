namespace Doka.Scim.Protocol.Search;

/// <summary>
///     Reports a temporal budget coordination failure and whether a previous change could already have committed.
/// </summary>
[PublicAPI]
public sealed class ScimSearchRateUnavailableException : Exception
{
    /// <summary>Creates a rate storage fault without exposing storage diagnostics on the wire.</summary>
    public ScimSearchRateUnavailableException(
        bool outcomeUnknown,
        Exception? innerException = null
    ) : base("Search rate coordination is unavailable.", innerException)
    {
        OutcomeUnknown = outcomeUnknown;
    }

    /// <summary>
    ///     True when a transaction outcome cannot be proven. A substitute budget cannot authorize a second attempt.
    /// </summary>
    public bool OutcomeUnknown { get; }
}
