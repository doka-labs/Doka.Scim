namespace Doka.Scim.Protocol.Bulk;

/// <summary>Identifies the member whose own validation failed inside a rolled-back dependency component.</summary>
[PublicAPI]
public sealed class ScimBulkCycleException : ScimProtocolException
{
    /// <summary>Creates the exception from the refusal of one member.</summary>
    /// <param name="index">The zero-based position of the member in the component.</param>
    /// <param name="failure">The refusal whose status, type and message the exception takes over.</param>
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
