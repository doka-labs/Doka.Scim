namespace Doka.Scim.Protocol.Events;

/// <summary>The shape of the answer to one push receipt or poll.</summary>
internal enum ScimSetDeliveryAnswer
{
    /// <summary>The method is not POST; the channel answers it with the methods in the outcome's allow list.</summary>
    Method,

    /// <summary>The content type is not the expected one, which the outcome names.</summary>
    UnsupportedMediaType,

    /// <summary>The pushed SET was durably received.</summary>
    Accepted,

    /// <summary>The poll result in the outcome is released to the caller.</summary>
    Polled,
}
