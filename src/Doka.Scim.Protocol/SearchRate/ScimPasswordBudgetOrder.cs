namespace Doka.Scim.Protocol.Search;

/// <summary>Determines how password candidates and general search charges interact.</summary>
[PublicAPI]
public enum ScimPasswordBudgetOrder
{
    /// <summary>Charge all applicable budgets only if the entire request is covered.</summary>
    Atomic,

    /// <summary>Keep an admitted general search charge if candidate admission subsequently fails.</summary>
    SearchFirst,

    /// <summary>Keep an admitted candidate charge if general search admission subsequently fails.</summary>
    CandidatesFirst,
}
