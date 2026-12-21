namespace Doka.Scim.Protocol.Filters;

/// <summary>SCIM presence and value comparison operators.</summary>
[PublicAPI]
public enum ScimFilterOperator
{
    /// <summary>Has a nonempty value.</summary>
    Present,

    /// <summary>Equal.</summary>
    Equal,

    /// <summary>Not equal.</summary>
    NotEqual,

    /// <summary>Contains.</summary>
    Contains,

    /// <summary>Starts with.</summary>
    StartsWith,

    /// <summary>Ends with.</summary>
    EndsWith,

    /// <summary>Greater than.</summary>
    GreaterThan,

    /// <summary>Greater than or equal.</summary>
    GreaterThanOrEqual,

    /// <summary>Less than.</summary>
    LessThan,

    /// <summary>Less than or equal.</summary>
    LessThanOrEqual,
}
