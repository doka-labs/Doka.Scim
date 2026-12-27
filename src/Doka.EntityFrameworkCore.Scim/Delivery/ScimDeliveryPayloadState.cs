namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stored payload state of a message, referenced by the host-generated EF model.</summary>
[PublicAPI]
[EditorBrowsable(EditorBrowsableState.Never)]
public enum ScimDeliveryPayloadState
{
    /// <summary>The message holds no values.</summary>
    Removed,

    /// <summary>The message holds the values it assigns.</summary>
    Stored,
}
