namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The stored keys under which the push slots of one policy are counted.</summary>
/// <param name="Installation">The key a new attempt occupies for the installation.</param>
/// <param name="Receiver">The key a new attempt occupies for the receiver group.</param>
/// <param name="Installations">The current and the previous installations.</param>
/// <param name="Receivers">The current and the previous receiver groups of these installations.</param>
internal sealed record ScimPushSlots(
    string Installation,
    string Receiver,
    string[] Installations,
    string[] Receivers
)
{
    /// <summary>Gets the keys of a valid policy.</summary>
    internal static ScimPushSlots Of(
        ScimPushPolicy policy
    )
    {
        var installation = InstallationKey(policy.InstallationId);
        var installations = policy
            .PreviousInstallations
            .Append(policy.InstallationId)
            .Distinct(StringComparer.Ordinal)
            .Select(InstallationKey)
            .ToArray();

        var groups = policy
            .PreviousReceiverGroups
            .Append(policy.ReceiverCapacityId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new ScimPushSlots(
            installation,
            ScimIdentityReservation.KeyFor("SET", installation, policy.ReceiverCapacityId),
            installations,
            installations
                .SelectMany(id => groups.Select(group => ScimIdentityReservation.KeyFor("SET", id, group)))
                .ToArray());
    }

    private static string InstallationKey(
        string id
    ) => ScimIdentityReservation.KeyFor("SET", "installation", id);
}
