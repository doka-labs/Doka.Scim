using System.Security.Authentication;
using Doka.Scim.Protocol.Bulk;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Host decisions the resolvers of <see cref="ScimProviderTestHost" /> read on every request.</summary>
internal sealed class ScimProviderTestPolicy
{
    internal const string TenantId = "tenant";
    internal const string SourceId = "source";
    internal static readonly Uri ServiceBase = new("https://scim.example" + ScimProviderTestHost.BasePath);

    /// <summary>Resource types passed to <c>MapScimProvider</c>; null maps the provider default.</summary>
    internal ScimResourceTypeDefinition[]? MountedTypes { get; init; }

    /// <summary>Resource types the discovery resolver passes; null passes no catalog.</summary>
    internal ScimResourceTypeDefinition[]? DiscoveryTypes { get; init; }

    /// <summary>Schema registry the discovery resolver passes; null passes none.</summary>
    internal ScimSchemaRegistry? DiscoveryRegistry { get; init; }

    /// <summary>Further route groups of the same host that map the complete provider as well.</summary>
    internal string[] AdditionalBasePaths { get; init; } = [];

    /// <summary>Tenant, source and client the resolvers bind a caller to; null binds every caller alike.</summary>
    internal Func<ClaimsPrincipal, (string TenantId, string SourceId, string ClientId)>? Connection { get; init; }

    /// <summary>Entry points the host maps; the default maps the complete provider.</summary>
    internal ScimTestMapping Mapping { get; init; }

    /// <summary>Resource body limit of <c>MapScimProvider</c>; null keeps its default.</summary>
    internal int? MaxBodyBytes { get; init; }

    /// <summary>Bulk limits the host registers; null registers none.</summary>
    internal ScimBulkOptions? BulkOptions { get; init; }

    internal ScimServiceCapabilities? Capabilities { get; init; }

    /// <summary>How the host sets up authentication; the default registers a scheme and its middleware.</summary>
    internal ScimTestAuthentication Authentication { get; init; }

    /// <summary>Whether the host calls <c>AddScimProvider</c>, as every host of the complete provider has to.</summary>
    internal bool ProviderServices { get; init; } = true;

    /// <summary>Whether the host runs <c>UseScimTransportSecurity</c> in front of its authentication.</summary>
    internal bool TransportSecurity { get; init; }

    /// <summary>
    /// Whether a test transport authority confirms the plain listener, standing in for a TLS terminator.
    /// </summary>
    internal bool TransportConfirmed { get; init; } = true;

    /// <summary>
    /// TLS version the host reports as negotiated on every request, standing in for a TLS listener; null reports
    /// none.
    /// </summary>
    internal SslProtocols? Handshake { get; init; }

    /// <summary>Receives what the host logs; null keeps the host's default logging only.</summary>
    internal ScimTestLog? Log { get; init; }

    /// <summary>Additional registrations of the host, such as its option instances.</summary>
    internal Action<IServiceCollection>? ConfigureServices { get; init; }

    /// <summary>The order of case-exact strings the host configures; null leaves the default.</summary>
    internal ScimTextOrder? TextOrder { get; init; }

    /// <summary>The query tracking default of the host context.</summary>
    internal QueryTrackingBehavior QueryTracking { get; init; } = QueryTrackingBehavior.TrackAll;

    internal HashSet<string> ProvisionedTypes { get; } = new(StringComparer.Ordinal)
    {
        "User",
        "Group",
    };

    /// <summary>
    ///     Operations the host resolver answers with no access, which a host may narrow beyond its channel.
    /// </summary>
    internal HashSet<ScimProvisioningOperation> DeniedOperations { get; } = [];

    /// <summary>
    ///     Tenants for which the host declares a channel of the same id; each caller runs as its tenant's.
    /// </summary>
    internal string[] ChannelTenants { get; init; } = [TenantId];

    /// <summary>Field grants of the channel of each tenant per mounted type; null grants every field.</summary>
    internal Func<ScimResourceTypeDefinition, ScimChannelResourceGrant>? ChannelGrant { get; init; }

    /// <summary>Further channels the host declares next to the channel of each tenant.</summary>
    internal Func<ScimResourceCatalog, IEnumerable<ScimChannel>>? ExtraChannels { get; set; }

    /// <summary>Maps a caller to a channel id; null maps it to the channel of its tenant.</summary>
    internal Func<ClaimsPrincipal, string?>? ChannelOf { get; set; }

    /// <summary>Gets the WWW-Authenticate value of the bearer test scheme, or null for "Bearer".</summary>
    internal string? Challenge { get; init; }

    /// <summary>Replaces the token claims the test scheme adds for a bearer token of the given name.</summary>
    internal Func<string, Claim[]>? TokenClaims { get; init; }

    /// <summary>Discovery endpoints the discovery access resolver answers with no access.</summary>
    internal HashSet<ScimDiscoveryEndpoint> DeniedDiscovery { get; } = [];

    /// <summary>Runs before every answer of the discovery access resolver.</summary>
    internal Func<ScimDiscoveryEndpoint, CancellationToken, Task>? BeforeDiscovery { get; set; }

    /// <summary>Runs before every answer of the provisioning access resolver.</summary>
    internal Func<ScimProvisioningOperation, CancellationToken, Task>? BeforeResolve { get; set; }

    internal Func<string, bool> CanReadSchema { get; set; } = _ => true;

    /// <summary>Narrows the read grant of the channel in the host resolver, as a host may.</summary>
    internal Func<string, string, bool> CanReadField { get; set; } = (_, _) => true;

    /// <summary>Narrows the write grant of the channel in the host resolver, as a host may.</summary>
    internal Func<string, string, bool> CanWriteField { get; set; } = (_, _) => true;

    /// <summary>
    /// Supplies the PUT omission rules of the authorized client; null leaves every omission a removal.
    /// </summary>
    internal Func<ScimResourceTypeDefinition, ScimPutPolicy?>? PutPolicy { get; set; }

    internal ScimSearchGrant? SearchGrant { get; set; }

    /// <summary>The database file of another host that keeps running and removes the file itself.</summary>
    internal ScimSqliteFile? SharedDatabase { get; init; }

    /// <summary>Host search budgets; null keeps the provider defaults.</summary>
    internal ScimSearchRateOptions? SearchRate { get; init; }

    /// <summary>Interceptors added to the host's database context, such as an injected database failure.</summary>
    internal IInterceptor[] Interceptors { get; init; } = [];

    /// <summary>
    /// Answers a successful PATCH with 204 unless the request names attributes; null keeps the default.
    /// </summary>
    internal bool? PreferNoContentForPatch { get; init; }

    /// <summary>Requires an If-Match precondition on PUT, PATCH and DELETE; null keeps the default.</summary>
    internal bool? RequireIfMatch { get; init; }

    /// <summary>Supplies the last-modified time the date preconditions compare against.</summary>
    internal Func<ScimResourceSnapshot, string, DateTimeOffset?>? RepresentationLastModified { get; init; }

    /// <summary>Retry identity the host attributes to the current write; null supplies none.</summary>
    internal ScimLogicalWriteIdentity? LogicalWrite { get; set; }

    /// <summary>Answers a failed write precondition with 412 even when the same write is proven committed.</summary>
    internal bool StrictWritePreconditions { get; set; }

    /// <summary>Answers a denied object of the caller's inventory with 403 instead of 404.</summary>
    internal bool DiscloseObjectDenial { get; init; }

    /// <summary>Refuses members that no schema defines instead of ignoring them.</summary>
    internal bool RejectUnknownMembers { get; init; }

    /// <summary>Stages every committed change of the profile's resource type for delivery; null stages none.</summary>
    internal ScimDeliveryProfile? DeliveryProfile { get; init; }

    /// <summary>Runs inside every write as a mapping of the host; null registers no mapping.</summary>
    internal Action? Mapped { get; init; }

    /// <summary>
    /// Hosts through <c>UseScimKestrelHosting</c> with these native overrides; null leaves Kestrel as is.
    /// </summary>
    internal Action<KestrelServerLimits>? KestrelLimits { get; init; }

    /// <summary>Applies to every endpoint of the SCIM route group, such as size-limit metadata on one route.</summary>
    internal Action<EndpointBuilder>? EndpointConvention { get; init; }

    /// <summary>Restricts the listener to these HTTP versions; null keeps the Kestrel default.</summary>
    internal HttpProtocols? Protocols { get; init; }

    internal (string TenantId, string SourceId, string ClientId) ConnectionOf(
        ClaimsPrincipal caller
    ) => Connection?.Invoke(caller) ?? (TenantId, SourceId, "client");
}
