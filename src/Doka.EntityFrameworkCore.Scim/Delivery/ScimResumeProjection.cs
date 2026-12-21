namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Approved host-side correction and newly computed owned target projection for one decision.</summary>
[PublicAPI]
public sealed record ScimResumeProjection(
    long DecisionRevision,
    long TargetRevision,
    JsonElement OwnedResource
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimResumeProjection);
}
