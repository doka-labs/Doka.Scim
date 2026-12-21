namespace Doka.Scim.Protocol.Mapping;

/// <summary>
///     Explicit multi-source resolution. The index list identifies exactly the authorized contributions used for the
///     result.
/// </summary>
[PublicAPI]
public sealed record ScimProfileChoice(
    JsonElement Value,
    IReadOnlyList<int> Used
);
