namespace Doka.Scim.Protocol.Events;

/// <summary>The feed's explicitly agreed representation contract.</summary>
[PublicAPI]
public enum ScimPublicationMode
{
    /// <summary>Publish authorized changed attribute names.</summary>
    Notice,

    /// <summary>Publish the processed operation using the method-specific representation.</summary>
    Full,

    /// <summary>Publish Full when the complete representation is proved, otherwise an agreed Notice.</summary>
    FullWithNoticeFallback,
}
