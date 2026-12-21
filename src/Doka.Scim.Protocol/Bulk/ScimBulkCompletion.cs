namespace Doka.Scim.Protocol.Bulk;

/// <summary>One actual dispatch result or one controlled per-operation failure.</summary>
[PublicAPI]
public sealed class ScimBulkCompletion
{
    /// <summary>Records the result already produced by the authorized write pipeline.</summary>
    public ScimBulkCompletion(
        ScimBulkOutcome outcome
    )
    {
        Outcome = outcome ?? throw new ArgumentNullException(nameof(outcome));
    }

    /// <summary>Records a client-safe protocol error.</summary>
    public ScimBulkCompletion(
        ScimProtocolException error
    )
    {
        Error = error ?? throw new ArgumentNullException(nameof(error));
    }

    /// <summary>Gets the committed outcome, if available.</summary>
    public ScimBulkOutcome? Outcome { get; }

    /// <summary>Gets the protocol failure, if present.</summary>
    public ScimProtocolException? Error { get; }
}
