namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     A released historical value before and after the change. Missing members represent unassigned values.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimJournalValues(
    JsonElement? Before,
    JsonElement? After
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimJournalValues);
}
