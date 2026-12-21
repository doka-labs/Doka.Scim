namespace Doka.Scim.Protocol.Patch;

/// <summary>One operation from a decoded PatchOp document. Its assignments belong to the same operation.</summary>
[PublicAPI]
public sealed class ScimPatchOperation
{
    internal ScimPatchOperation(
        ScimPatchAction action,
        ImmutableArray<ScimPatchAssignment> assignments,
        ScimFilterLimits pathLimits,
        ImmutableArray<string> memberIds = default,
        bool agreedElement = false
    )
    {
        PathLimits = pathLimits;
        AgreedElement = agreedElement;
        Action = action;
        Assignments = assignments;
        MemberIds = memberIds.IsDefault
            ? []
            : memberIds;
    }

    internal ScimFilterLimits PathLimits { get; }

    /// <summary>
    ///     Gets whether the operation sets or removes one sub-attribute of the element a host's member agreement
    ///     identifies: an add or replace whose selector matches no element creates it from the selector's
    ///     comparisons, and a remove also removes an element that keeps nothing but them.
    /// </summary>
    /// <remarks>
    ///     WHY: RFC 7644 section 3.5.2.3 answers a selector without a match with <c>noTarget</c>. Only a request that
    ///     a host's member agreement rewrote carries such an operation, so a mapped member keeps the other
    ///     sub-attributes of its element instead of replacing the whole element.
    /// </remarks>
    internal bool AgreedElement { get; }

    /// <summary>Gets the operation, distinguishing selective membership removal from ordinary removal.</summary>
    public ScimPatchAction Action { get; }

    /// <summary>Gets all resolved assignments of the original operation.</summary>
    public ImmutableArray<ScimPatchAssignment> Assignments { get; }

    /// <summary>Gets the exact nonempty identifiers requested by a selective membership removal.</summary>
    [JsonIgnore]
    public ImmutableArray<string> MemberIds { get; }
}
