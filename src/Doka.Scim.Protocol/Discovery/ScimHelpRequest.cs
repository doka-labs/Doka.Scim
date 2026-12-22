namespace Doka.Scim.Protocol.Discovery;

/// <summary>The transport-free input of one read of the generated help page.</summary>
internal sealed class ScimHelpRequest
{
    /// <summary>Gets the method exactly as the transport received it.</summary>
    internal required string Method { get; init; }

    /// <summary>Gets the coordinator that admits the work of the read.</summary>
    internal required IScimAdmissionCoordinator Admission { get; init; }

    /// <summary>Gets the raw field lines of the request conditions.</summary>
    internal required ScimConditionFields Conditions { get; init; }

    /// <summary>Gets what the service configuration needs from the hosting channel.</summary>
    internal required ScimDiscoveryChannel Channel { get; init; }

    /// <summary>Gets whether the caller may reach the schema descriptions on this mapping.</summary>
    internal required bool ReadsSchemas { get; init; }

    /// <summary>Gets whether the caller may reach the resource types on this mapping.</summary>
    internal required bool ReadsResourceTypes { get; init; }
}
