namespace Doka.Scim.Protocol.Delivery;

/// <summary>Operational notification stage for one correlated incident.</summary>
[PublicAPI]
public enum ScimIncidentStage
{
    /// <summary>First detected blockage.</summary>
    Opened,

    /// <summary>An additional authorized effect became blocked by the same incident.</summary>
    AdditionalImpact,

    /// <summary>Higher-priority escalation.</summary>
    Escalated,

    /// <summary>Periodic reminder after escalation.</summary>
    Reminder,

    /// <summary>Target recovery is proved.</summary>
    Cleared,
}
