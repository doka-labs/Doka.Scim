namespace Doka.Scim.Protocol.Accounts;

/// <summary>The rule that produced the desired status of an account.</summary>
[PublicAPI]
public enum ScimAccountStatusOrigin
{
    /// <summary>The provider manages no status for the account.</summary>
    Unmanaged = 0,

    /// <summary>The leading source supplied the value.</summary>
    SourceValue = 1,

    /// <summary>The initial rule for a new account set the value, because no leading source supplied one.</summary>
    NewAccountRule = 2,

    /// <summary>The administrative status of an existing account was kept when it was linked.</summary>
    ExistingAccount = 3,

    /// <summary>The rule for existing accounts replaced their administrative status.</summary>
    ExistingAccountRule = 4,

    /// <summary>The last desired status stays in effect, because the leading source supplies no value now.</summary>
    Retained = 5,

    /// <summary>The rule for a removed <c>active</c> set the value.</summary>
    RemovedActiveRule = 6,

    /// <summary>The leading link ended, and the rule for a lost leader set the value.</summary>
    LostLeader = 7,

    /// <summary>The leading link ended, and the policy keeps the last desired status.</summary>
    RetainedAfterLostLeader = 8,

    /// <summary>The aggregation rule of the policy computed the value.</summary>
    Aggregated = 9,

    /// <summary>Status management ended, and the status was handed over to local administration.</summary>
    HandedOver = 10,
}
