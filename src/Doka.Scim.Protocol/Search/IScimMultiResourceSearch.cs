namespace Doka.Scim.Protocol.Search;

/// <summary>Executes root searches in a shared order over independently authorized resource types.</summary>
[PublicAPI]
public interface IScimMultiResourceSearch
{
    /// <summary>
    ///     Returns a single coherent page with its total before seeking or offset. Each request carries its own object
    ///     and field grant.
    /// </summary>
    Task<ScimIdentityPage> SearchAsync(
        IReadOnlyList<ScimIdentitySearchRequest> requests,
        CancellationToken cancellationToken
    );
}
