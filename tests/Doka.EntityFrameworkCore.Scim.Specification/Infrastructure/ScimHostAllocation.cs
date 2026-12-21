namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The id allocation, endpoint resolution and authentication choice of the adapter host: fixed ids for the
/// membership tenant, opaque and colliding ids for the allocation tenant, random ids elsewhere.
/// </summary>
internal sealed class ScimHostAllocation : IScimEndpointAuthenticationPolicy, IScimEnterpriseEndpointResolver
{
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
    ) => Task.FromResult<ScimEnterpriseEndpoints?>(
        new ScimEnterpriseEndpoints("https://control.example.test/" + deviceId));

    internal static void Configure(
        IServiceCollection services
    )
    {
        services.AddSingleton<IScimEnterpriseEndpointResolver, ScimHostAllocation>();
        services.AddSingleton<IScimEndpointAuthenticationPolicy, ScimHostAllocation>();
        services.AddScoped(_ => new ScimResourceIdAllocator(
            Allocate,
            (tenant, source) => tenant == "allocation" && source == "opaque"));

        static string Allocate(
            string tenant,
            string source,
            string type
        )
        {
            if (tenant == "membership")
            {
                return type switch
                {
                    "User" => "0e117447-178d-451f-bc74-bf023371279c",
                    "Group" => "70417589-c983-49ae-8c31-bbc1a44ee00f",
                    _ => throw new InvalidOperationException(type),
                };
            }

            if (tenant == "allocation"
                && source == "cross-type"
                && type is "EndpointApp" or "User")
            {
                return "b32e91f4-4d3e-4bb3-9c60-675eaeb9d341";
            }

            if (tenant != "allocation"
                || type != "EndpointApp")
            {
                return Guid
                    .NewGuid()
                    .ToString("D");
            }

            return source switch
            {
                "opaque" => "standalone % device",
                "collision" => "7df55332-b5e2-4c98-b01b-1e76d85e1cfc",
                _ => Guid
                    .CreateVersion7()
                    .ToString("D"),
            };
        }
    }
}
