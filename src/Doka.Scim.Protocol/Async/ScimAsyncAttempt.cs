namespace Doka.Scim.Protocol.Async;

/// <summary>
///     Names the state of a pending operation that a worker read or created. A store applies a change of the
///     schedule or a final failure only while the operation is still in exactly this state.
/// </summary>
/// <param name="Intent">The pending operation.</param>
/// <param name="Number">Its <see cref="ScimAsyncRecord.Attempts" /> in that state.</param>
/// <param name="Due">Its <see cref="ScimAsyncRecord.NextAttempt" /> in that state.</param>
[PublicAPI]
public sealed record ScimAsyncAttempt(
    ScimAsyncIntent Intent,
    int Number,
    DateTimeOffset Due
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAsyncAttempt);
}
