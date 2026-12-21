namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The transport-free result of one Bulk request, for the channel to answer with.</summary>
internal sealed record ScimBulkOperationOutcome
{
    /// <summary>Gets the shape of the answer.</summary>
    internal required ScimBulkOperationAnswer Answer { get; init; }

    /// <summary>Gets the methods the Bulk endpoint allows, for a method answer.</summary>
    internal string? Allow { get; init; }

    /// <summary>Gets the released BulkResponse, for a result answer.</summary>
    internal JsonObject? Result { get; init; }

    /// <summary>Gets the accepted state, for an accepted answer.</summary>
    internal ScimAsyncAccepted? Accepted { get; init; }
}
