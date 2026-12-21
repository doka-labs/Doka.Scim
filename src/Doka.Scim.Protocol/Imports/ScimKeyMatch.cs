namespace Doka.Scim.Protocol.Importing;

/// <summary>The result of resolving a customer key: the id of its one resource, or whether several match.</summary>
/// <param name="Id">The id of the one matching resource, or null when none or several match.</param>
/// <param name="Ambiguous">Whether several resources match the key.</param>
internal readonly record struct ScimKeyMatch(
    string? Id,
    bool Ambiguous
);
