namespace Doka.AspNetCore.Scim.Events;

/// <summary>Supplies active, authorized event subscriptions for an exact SCIM source and subject.</summary>
[PublicAPI]
public interface IScimPublicationSubscriptions
{
    /// <summary>Returns the authorized feeds whose declared coverage includes the historical change.</summary>
    Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
        ScimPublicationChange change,
        CancellationToken cancellationToken
    );
}
