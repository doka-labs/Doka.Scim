namespace Doka.Scim.Protocol.Events;

/// <summary>
///     One approved recipient, contract revision and independently authorized data and metadata disclosures.
/// </summary>
[PublicAPI]
public sealed record ScimPublicationTarget(
    ScimSetFeedGrant Grant,
    string Agreement,
    Func<string, bool> AllowsSchema,
    Func<string, string, bool> AllowsField,
    Func<string, bool> AllowsChangedPath,
    ScimPublicationMode Mode = ScimPublicationMode.Notice,
    bool RequireRepresentableBeforeCommit = false,
    ScimConfirmedLifecycle? ConfirmedLifecycle = null,
    bool CoupleActive = false
)
{
    /// <summary>Additional trusted predecessor requirements for this publication target.</summary>
    public ScimPushPrerequisites Prerequisites { get; init; } = new();

    /// <summary>
    ///     Gets the scope whose view the payload shows, or null for the scope of the feed. A feed bound to a channel
    ///     receives the scope of its channel, which hides elements of type values the channel cannot read.
    /// </summary>
    internal ScimProvisioningScope? Recipient { get; init; }
}
