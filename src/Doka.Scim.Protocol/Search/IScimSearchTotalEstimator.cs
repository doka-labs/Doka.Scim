namespace Doka.Scim.Protocol.Search;

/// <summary>
///     Host-qualified cursor count provider. It shares the active host context and transaction with the relational
///     query.
/// </summary>
[PublicAPI]
public interface IScimSearchTotalEstimator
{
    /// <summary>Identifies the authorized estimator, scope, accuracy contract and revision.</summary>
    string ContractId { get; }

    /// <summary>Computes a qualified count for the complete authorized query before seek and page limits.</summary>
    Task<ScimSearchTotal> EstimateAsync(
        IReadOnlyList<ScimIdentitySearchRequest> requests,
        CancellationToken cancellationToken
    );
}
