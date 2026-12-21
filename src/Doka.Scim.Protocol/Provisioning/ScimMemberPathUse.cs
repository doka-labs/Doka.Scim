namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Where an attribute path that may name an agreed member occurs.</summary>
internal enum ScimMemberPathUse
{
    /// <summary>An entry of <c>attributes</c>.</summary>
    Include,

    /// <summary>An entry of <c>excludedAttributes</c>.</summary>
    Exclude,

    /// <summary>The <c>sortBy</c> path.</summary>
    Sort,
}
