namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     The transport-free input of one operation on a single resource or on the subject alias: the addressed
///     resource, the conditions and the suppliers that the operation calls at the point where it needs their values.
/// </summary>
/// <remarks>
///     WHY: The body and the attribute selection are read through suppliers because reading them can fail, and
///     those failures must keep their place after the authorization of the operation.
/// </remarks>
internal sealed class ScimResourceOperationRequest
{
    /// <summary>Gets the addressed resource type, or null for the subject alias.</summary>
    internal required ScimResourceTypeDefinition? Type { get; init; }

    /// <summary>Gets the addressed resource id, or null for a creation and for the subject alias.</summary>
    internal required string? Id { get; init; }

    /// <summary>Gets the resource types the subject alias may resolve to.</summary>
    internal ScimResourceTypeDefinition[]? AliasTypes { get; init; }

    /// <summary>Gets the negotiated response media type.</summary>
    internal required string MediaType { get; init; }

    /// <summary>Gets the raw field lines of the request conditions.</summary>
    internal required ScimConditionFields Conditions { get; init; }

    /// <summary>Gets the coordinator that admits the work of the operation.</summary>
    internal required IScimAdmissionCoordinator Admission { get; init; }

    /// <summary>Gets the decoding limits of the operation.</summary>
    internal required Func<ScimOperationContext, ScimBodyLimits> BodyLimits { get; init; }

    /// <summary>Reads the attribute selection; called once, after the authorization.</summary>
    internal required Func<(string[]? Include, string[]? Exclude)> ReadSelection { get; init; }

    /// <summary>Reads the request body of a write; called once, after the authorization.</summary>
    internal required Func<CancellationToken, Task<ReadOnlyMemory<byte>>> ReadBodyAsync { get; init; }

    /// <summary>Gets whether the transport has already started the response.</summary>
    internal required Func<bool> ResponseStarted { get; init; }

    /// <summary>Gets the record key a creation claims in the store, or null.</summary>
    internal string? CreationClaim { get; init; }

    /// <summary>Gets the customer keys the write was resolved by, or null for a write addressed by its id.</summary>
    internal ScimKeyBinding? KeyBinding { get; init; }

    /// <summary>Gets the stored values a change leaves alone although its body lacks them, or null.</summary>
    internal ScimKeptValues? KeptValues { get; init; }

    /// <summary>
    ///     Gets the fields of its channel the write states completely, or null. Such a PATCH may have an empty body.
    /// </summary>
    internal ScimOwnFields? OwnFields { get; init; }

    /// <summary>Gets the file record the write belongs to, or null.</summary>
    internal ScimFileWrite? FileWrite { get; init; }

    /// <summary>Gets what the acceptance of a write for asynchronous execution needs from the channel; null when the
    ///     channel has no asynchronous execution.</summary>
    internal ScimAsyncChannel? Async { get; init; }

    /// <summary>
    ///     Receives the location of the subject's bound resource once the operation has checked the binding, so that
    ///     the channel can report it on an error answer; null when the channel reports none.
    /// </summary>
    internal Action<string>? BoundSubject { get; init; }

    /// <summary>The write that the operation offers for asynchronous execution.</summary>
    internal sealed record AsyncWrite(
        ScimProvisioningAccess Access,
        ScimResourceTypeDefinition Type,
        string? Id,
        ReadOnlyMemory<byte> Bytes,
        string[]? Include,
        string[]? Exclude,
        string MediaType,
        ScimMeBinding? Alias
    );
}
