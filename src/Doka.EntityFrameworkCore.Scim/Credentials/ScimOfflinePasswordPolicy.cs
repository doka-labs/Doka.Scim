namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Uses the shared embedded D145 blocklist and the caller's released resource and service context.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimOfflinePasswordPolicy : IScimPasswordAssignmentPolicy
{
    // WHY: Activation is shared even in a host which resolves the store without running a hosted-service lifecycle.
    private readonly Task _initialization = ScimPasswordBlocklist.Default.ActivateAsync(CancellationToken.None);

    /// <inheritdoc />
    public bool UsesBaselineLengthLimits => true;

    /// <inheritdoc />
    public Task ActivateAsync(
        CancellationToken cancellationToken
    ) => _initialization.WaitAsync(cancellationToken);

    /// <inheritdoc />
    public Task WaitUntilReadyAsync(
        CancellationToken cancellationToken
    ) => ScimPasswordBlocklist.Default.WaitUntilReadyAsync(cancellationToken);

    /// <inheritdoc />
    public bool Allows(
        ScimProvisioningScope scope,
        ReadOnlySpan<byte> prepared,
        IReadOnlyList<string> context
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(context);

        return ScimPasswordBlocklist.Default.Allows(prepared, context);
    }
}
