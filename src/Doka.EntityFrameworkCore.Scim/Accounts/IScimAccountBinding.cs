namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authorized host account binding, local security state and provider-owned effects in the current
/// transaction.</summary>
/// <remarks>
///     The host must protect account incarnation, local rights ownership and local security locks in the same commit.
///     Changes to provider rights apply only to the provider's ownership records. Local and foreign grants have their
///     own
///     owners.
/// </remarks>
[PublicAPI]
public interface IScimAccountBinding<in TContext>
    where TContext : DbContext
{
    /// <summary>
    ///     Resolves or creates a trusted local target when automatic linking is permitted. Return null for no
    ///     authorized
    ///     match.
    /// </summary>
    Task<ScimAccountIdentity?> ResolveAsync(
        TContext db,
        ScimProvisioningScope scope,
        string target,
        string userId,
        CancellationToken cancellationToken
    );

    /// <summary>Reads administrative state and lock independently and verifies the stable account
    /// incarnation.</summary>
    Task<ScimLocalAccount> ReadAsync(
        TContext db,
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity account,
        CancellationToken cancellationToken
    );

    /// <summary>Authorizes the named target administration operation before it observes or modifies local
    /// state.</summary>
    Task AuthorizeAsync(
        TContext db,
        ScimProvisioningScope scope,
        string target,
        string operation,
        string? userId,
        ScimAccountIdentity? account,
        CancellationToken cancellationToken
    );
}
