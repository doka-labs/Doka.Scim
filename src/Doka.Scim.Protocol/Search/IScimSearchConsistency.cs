namespace Doka.Scim.Protocol.Search;

/// <summary>
///     Explicit host search provider with a qualified consistency policy for single and multi-type searches.
/// </summary>
/// <remarks>
///     Each page enforces fresh authorization. A snapshot policy retains both membership and resource revisions
///     through its promised lifetime.
///     Each returned snapshot declares its base schema and only extensions of its row's registered
///     type. If the authorized snapshot contains meta.resourceType, it names that same type.
/// </remarks>
[PublicAPI]
public interface IScimSearchConsistency : IScimIdentitySearch, IScimMultiResourceSearch
{
    /// <summary>Immutable identity and version of this query and continuation contract.</summary>
    string ContractId { get; }
}
