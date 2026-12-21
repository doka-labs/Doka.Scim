namespace Doka.Scim.Protocol.Search;

/// <summary>Authorizes and charges local User.password equality candidates without receiving their values.</summary>
[PublicAPI]
public interface IScimPasswordCandidateAdmission
{
    /// <summary>
    ///     Checks current scoped authority, records secret-free evidence and charges both candidate budgets.
    /// </summary>
    Task AdmitLocalAsync(
        ScimProvisioningScope scope,
        int occurrences,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Requires approval of every participating User scope in one inventory and charges the candidate count once.
    /// </summary>
    Task AdmitLocalSearchAsync(
        ImmutableArray<ScimProvisioningScope> scopes,
        int occurrences,
        CancellationToken cancellationToken
    )
    {
        if (scopes.IsDefaultOrEmpty)
        {
            throw new ArgumentException("At least one comparison scope is required.", nameof(scopes));
        }

        if (scopes.Length == 1)
        {
            return AdmitLocalAsync(scopes[0], occurrences, cancellationToken);
        }

        throw new ScimProtocolException(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "Multi-resource credential comparison admission is unavailable.");
    }
}
