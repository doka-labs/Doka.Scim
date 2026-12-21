namespace Doka.Scim.Protocol.Events;

/// <summary>
///     A committed transition from one authorized application/link history, in contiguous sequence starting at one.
/// </summary>
[PublicAPI]
public sealed record ScimApplicationEffect(
    string Tenant,
    string Source,
    string Application,
    string Link,
    string Signal,
    string SubjectUri,
    string Operation,
    string EffectRevision,
    long Sequence,
    long ResourceRevision,
    long LinkRevision,
    long MappingRevision,
    bool Active,
    DateTimeOffset Occurred
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimApplicationEffect);
}
