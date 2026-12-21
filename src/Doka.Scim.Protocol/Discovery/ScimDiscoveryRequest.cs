namespace Doka.Scim.Protocol.Discovery;

/// <summary>
///     The transport-free input of one discovery read: the addressed document, the conditions and the suppliers
///     that the read calls at the point where it needs their values.
/// </summary>
/// <remarks>
///     WHY: The item id is read through a supplier because reading it can fail, and that failure must keep its
///     place after the access, method and filter checks.
/// </remarks>
internal sealed class ScimDiscoveryRequest
{
    /// <summary>Gets the addressed discovery endpoint.</summary>
    internal required ScimDiscoveryEndpoint Endpoint { get; init; }

    /// <summary>Gets the raw id of the addressed entry, or null for the endpoint itself.</summary>
    internal required string? Id { get; init; }

    /// <summary>Gets the method exactly as the transport received it.</summary>
    /// <remarks>WHY: A method name in another case is a different method and must not be served as a read.</remarks>
    internal required string Method { get; init; }

    /// <summary>Gets the coordinator that admits the work of the read.</summary>
    internal required IScimAdmissionCoordinator Admission { get; init; }

    /// <summary>Gets the raw field lines of the request conditions.</summary>
    internal required ScimConditionFields Conditions { get; init; }

    /// <summary>Gets whether the request asks for a filter; called once, after the method check.</summary>
    internal required Func<bool> HasFilter { get; init; }

    /// <summary>Resolves the raw id to the addressed id; called once, after the filter check.</summary>
    internal required Func<string, string> ResolveId { get; init; }

    /// <summary>Gets what the service configuration needs from the hosting channel; null for a bare channel.</summary>
    internal ScimDiscoveryChannel? Channel { get; init; }
}
