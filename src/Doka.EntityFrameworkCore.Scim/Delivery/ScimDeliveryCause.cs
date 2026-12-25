namespace Doka.EntityFrameworkCore.Scim;

/// <summary>What a staged message builds on: the causing write, the revision before it and the altered released
/// fields.</summary>
internal sealed record ScimDeliveryCause(
    string? Change,
    long? PreviousRevision,
    string? ChangedFields
)
{
    /// <summary>A message that states a complete correction and builds on no earlier revision.</summary>
    internal static ScimDeliveryCause None { get; } = new(null, null, null);
}
