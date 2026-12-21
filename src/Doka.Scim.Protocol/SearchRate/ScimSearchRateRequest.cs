namespace Doka.Scim.Protocol.Search;

internal sealed record ScimSearchRateRequest(
    ScimOperationContext Context,
    ScimProvisioningScope Scope,
    ScimSearchRateOptions Options,
    Func<CancellationToken, Task<bool>> Reauthorize,
    int Candidates = 0
);
