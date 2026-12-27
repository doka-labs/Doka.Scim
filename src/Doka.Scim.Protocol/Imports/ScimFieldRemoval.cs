namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     How many resources lose their value of one field in a complete run of an extra source, without resource ids and
///     without values.
/// </summary>
/// <param name="Kind">The resource kind.</param>
/// <param name="Field">
///     The attribute path of the schema, such as <c>name.givenName</c>, <c>emails</c> for every email type together, or
///     an extension field after its schema URI and a colon.
/// </param>
/// <param name="Planned">The number of resources whose value of this field the run plans to clear.</param>
/// <param name="Carriers">The number of resources whose value of this field the channel wrote before the run.</param>
[PublicAPI]
public sealed record ScimFieldRemoval(
    ScimSourceSyncKind Kind,
    string Field,
    int Planned,
    int Carriers
)
{
    /// <summary>
    ///     Gets whether the planned removals exceed the field safeguard, whether or not a release allowed them.
    /// </summary>
    public bool Exceeded { get; init; }
}
