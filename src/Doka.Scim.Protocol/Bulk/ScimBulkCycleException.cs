namespace Doka.Scim.Protocol.Bulk;

/// <summary>Identifies the member whose own validation failed inside a rolled-back dependency component.</summary>
[PublicAPI]
public sealed class ScimBulkCycleException : ScimProtocolException
{
    /// <summary>Identifies the member whose own validation failed inside a rolled-back dependency component.</summary>
    public ScimBulkCycleException(
        int index,
        ScimProtocolException failure
    ) : base(
        Required(failure)
            .Status,
        failure.ScimType,
        failure.Message)
    {
        Index = index;
    }

    /// <summary>Zero-based position in the component passed to the store.</summary>
    public int Index { get; }

    private static ScimProtocolException Required(
        ScimProtocolException failure
    )
    {
        ArgumentNullException.ThrowIfNull(failure);

        return failure;
    }
}
