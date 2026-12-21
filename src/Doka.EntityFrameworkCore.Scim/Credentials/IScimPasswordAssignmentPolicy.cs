namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Evaluates the configured assignment policies, including the complete required blocklist.</summary>
[PublicAPI]
public interface IScimPasswordAssignmentPolicy
{
    /// <summary>Applies the configured SCIM baseline length bounds when this policy explicitly includes them.</summary>
    bool UsesBaselineLengthLimits => false;

    /// <summary>Starts coordinated initialization when the host activates this selected assignment policy.</summary>
    Task ActivateAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    /// <summary>Awaits initialization within the current operation budget.</summary>
    Task WaitUntilReadyAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    /// <summary>Checks the assignment using only values released for observable use in this decision.</summary>
    bool Allows(
        ScimProvisioningScope scope,
        ReadOnlySpan<byte> prepared,
        IReadOnlyList<string> context
    );
}
