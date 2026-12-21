namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Records that the host called <c>AddScimProvider</c>.</summary>

// WHY: AddScimProvider registers hosted workers and protection services that a host can also register one by
// one, so their presence does not show whether the complete set was requested. The marker does.
internal sealed class ScimProviderServices;
