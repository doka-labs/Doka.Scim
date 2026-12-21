namespace Doka.Scim.Protocol.Resources;

/// <summary>Documented selection for one explicitly qualified duplicate member.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimDuplicateChoice
{
    /// <summary>Keeps the first occurrence in transmitted object order.</summary>
    First,

    /// <summary>Keeps the last occurrence in transmitted object order.</summary>
    Last,
}
