namespace Doka.Scim.Protocol.Events;

/// <summary>The push slots of one policy and the events that wait for a slot.</summary>
/// <remarks>
///     Every worker of an installation counts against the same limits. After a limit was lowered, the occupied slots
///     can exceed it until their attempts end. An expired slot stays occupied until its attempt is recovered.
/// </remarks>
/// <param name="InstallationOccupied">The slots all receivers of the installation occupy.</param>
/// <param name="InstallationExpired">The occupied slots of the installation past their deadline.</param>
/// <param name="InstallationLimit">The installation limit of the policy.</param>
/// <param name="ReceiverOccupied">The slots the receiver group occupies.</param>
/// <param name="ReceiverExpired">The occupied slots of the receiver group past their deadline.</param>
/// <param name="ReceiverLimit">The receiver limit of the policy.</param>
/// <param name="Waiting">The events of the given feeds that are due and have no slot.</param>
/// <param name="OldestWait">How long the oldest of them has been due, or null when none waits.</param>
[PublicAPI]
public sealed record ScimPushCapacity(
    int InstallationOccupied,
    int InstallationExpired,
    int InstallationLimit,
    int ReceiverOccupied,
    int ReceiverExpired,
    int ReceiverLimit,
    int Waiting,
    TimeSpan? OldestWait
);
