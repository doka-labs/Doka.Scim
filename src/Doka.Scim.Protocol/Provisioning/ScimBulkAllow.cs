namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The methods the Bulk endpoint allows, kept once the request is known to be a Bulk POST.</summary>
/// <remarks>
///     WHY: Every later answer of the request reports them, including the failures the channel maps itself, so they
///     live on the operation context instead of on the outcome.
/// </remarks>
internal sealed record ScimBulkAllow(string Methods);
