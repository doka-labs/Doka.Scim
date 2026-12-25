namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Uses the shared embedded D145 blocklist and the caller's released resource and service context.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimOfflinePasswordPolicy : IScimPasswordAssignmentPolicy
{
    private readonly ScimPasswordBlocklist _blocklist;

    /// <summary>Uses the shared embedded blocklist, which the first activation or password assignment loads.</summary>
    public ScimOfflinePasswordPolicy() : this(ScimPasswordBlocklist.Default) { }

    internal ScimOfflinePasswordPolicy(
        ScimPasswordBlocklist blocklist
    )
    {
        _blocklist = blocklist;
    }

    /// <inheritdoc />
    public bool UsesBaselineLengthLimits => true;

    /// <inheritdoc />
    public Task ActivateAsync(
        CancellationToken cancellationToken
    ) => _blocklist.ActivateAsync(cancellationToken);

    // WHY: The store resolves this policy for every request, also for reads. The list of about 20 MB is therefore
    // loaded by the first assignment that needs it, and a host without an activation step works as well.
    /// <inheritdoc />
    public Task WaitUntilReadyAsync(
        CancellationToken cancellationToken
    ) => _blocklist.ActivateAsync(cancellationToken);

    /// <inheritdoc />
    public bool Allows(
        ScimProvisioningScope scope,
        ReadOnlySpan<byte> prepared,
        IReadOnlyList<string> context
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(context);

        return _blocklist.Allows(prepared, context);
    }
}
