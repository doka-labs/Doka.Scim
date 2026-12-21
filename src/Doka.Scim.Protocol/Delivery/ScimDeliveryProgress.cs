namespace Doka.Scim.Protocol.Delivery;

/// <summary>Result of one scheduler pass for a configured delivery target.</summary>
[PublicAPI]
public enum ScimDeliveryProgress
{
    /// <summary>No eligible work was found.</summary>
    Idle,

    /// <summary>One message was durably confirmed by its target.</summary>
    Confirmed,

    /// <summary>The message is waiting for its next bounded attempt.</summary>
    Retrying,

    /// <summary>The message requires authorized recovery or clarification.</summary>
    Blocked,

    /// <summary>A newer claim owns the result.</summary>
    ClaimLost,
}
