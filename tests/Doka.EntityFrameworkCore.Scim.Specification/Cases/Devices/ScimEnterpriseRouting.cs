namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Host context and enterprise endpoint routing shared by the enterprise reference cases.</summary>
internal static class ScimEnterpriseRouting
{
    internal sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>
    /// Resolves every device to its own control endpoint, optionally with its own telemetry endpoint, and decides how
    /// a deleted endpoint app treats the devices that still reference it.
    /// </summary>
    internal sealed class Routing : IScimEnterpriseEndpointResolver, IScimEndpointAuthenticationPolicy,
        IScimEnterpriseReferenceDeletion
    {
        /// <summary>The endpoint app ids of the latest resolution.</summary>
        internal IReadOnlyList<string> LastLiveApps { get; private set; } = [];

        internal bool Telemetry { get; init; }

        /// <summary>
        /// Resolves every device to one control endpoint, or, with telemetry, to one telemetry endpoint.
        /// </summary>
        internal bool Shared { get; init; }

        internal ScimEnterpriseReferenceDisposition Disposition { get; set; }

        internal bool AllowCleanup { get; set; }

        internal string? DeniedDevice { get; set; }

        internal ScimResourceCatalog? CleanupCatalog { get; set; }

        public ScimEndpointAuthentication ChooseAuthentication(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            JsonElement certificateInfo
        ) => ScimEndpointAuthentication.Prearranged;

        public Task<ScimEnterpriseEndpoints?> ResolveAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string deviceId,
            IReadOnlyList<string> endpointApplicationIds,
            CancellationToken cancellationToken
        )
        {
            LastLiveApps = endpointApplicationIds;

            return Task.FromResult<ScimEnterpriseEndpoints?>(
                new Dictionary<bool, ScimEnterpriseEndpoints>
                {
                    [false] = new(
                        "https://services.example/control/"
                        + (Shared && !Telemetry
                            ? "all"
                            : deviceId)),
                    [true] = new(
                        "https://services.example/control/" + deviceId,
                        "https://services.example/telemetry/"
                        + (Shared
                            ? "all"
                            : deviceId)),
                }[Telemetry]);
        }

        public ScimEnterpriseReferenceDisposition GetDisposition(
            ScimProvisioningScope scope,
            string endpointApplicationId
        ) => Disposition;

        public ScimProvisioningScope? AuthorizeCleanup(
            ScimProvisioningScope requester,
            string endpointApplicationId,
            string deviceId
        )
        {
            if (!AllowCleanup
                || deviceId == DeniedDevice)
            {
                return null;
            }

            return CleanupCatalog is null
                ? requester
                : requester.WithReferenceCatalog(CleanupCatalog);
        }
    }
}
