namespace Doka.Scim.Protocol.Events;

/// <summary>Completes an explicitly approved publisher obligation without claiming peer receipt.</summary>
[PublicAPI]
public interface IScimSetTerminationStore
{
    /// <summary>
    ///     Records the terminal decision only for the matching original without a prior acknowledgment or active
    ///     physical sender.
    /// </summary>
    Task<bool> EndAsync(
        ScimSetFeed feed,
        ScimSetTermination decision,
        CancellationToken cancellationToken
    );
}
