namespace Doka.Scim.Protocol.Accounts;

/// <summary>Facts obtained from the host under its local concurrency and security contract.</summary>
[PublicAPI]
public sealed record ScimLocalAccount(
    bool AdministrativeActive,
    bool SecurityLocked,
    bool NewlyCreated = false,
    IReadOnlySet<string>? SuppressProviderRights = null,
    bool SuppressAllProviderRights = false
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimLocalAccount);
}
