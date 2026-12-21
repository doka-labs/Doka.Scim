namespace Doka.Scim.Protocol.Filters;

/// <summary>Outcome of parsing filter syntax before schema binding.</summary>
[PublicAPI]
public enum ScimFilterError
{
    /// <summary>The filter parsed successfully.</summary>
    None,

    /// <summary>The grammar, operator, path spelling or literal is invalid.</summary>
    InvalidFilter,

    /// <summary>Too many simultaneously open groups.</summary>
    DepthLimit,

    /// <summary>Too many atomic conditions in the complete filter.</summary>
    ConditionLimit,

    /// <summary>The decoded input exceeds the UTF-8 budget.</summary>
    TextLimit,
}
