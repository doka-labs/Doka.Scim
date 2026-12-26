namespace Doka.Scim.Protocol.Search;

/// <summary>Decides whether a search binding has what it needs, for the search core and the host diagnostics.</summary>
internal static class ScimSearchPrerequisites
{
    /// <summary>The contract identifier of the built-in live keyset view, which a host view must not reuse.</summary>
    private const string LiveKeysetContract = "live-keyset-v1";

    internal static bool CanSearch(
        [NotNullWhen(true)] ScimProvisioningAccess? access,
        ScimResourceTypeDefinition type
    )
    {
        var schema = type.BaseSchema.Id;

        return access is not null
            && access.CanReadSchema(schema)
            && access.CanReadField(schema, ScimAttributeNames.Id)
            && access.CanReadField(schema, ScimAttributeNames.Schemas);
    }

    internal static bool IsDevice(
        ScimResourceTypeDefinition type
    ) => type.BaseSchema.Id == ScimDeviceSchemas.Device.Id || type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id;

    internal static bool ValidConsistency(
        ScimSearchGrant grant
    ) => grant.Consistency is not { } view
        || (!string.IsNullOrWhiteSpace(view.ContractId) && view.ContractId != LiveKeysetContract);

    /// <summary>Lists the services a search of the binding needs and the host has not registered.</summary>
    internal static List<string> MissingExecution(
        IServiceProvider services,
        ScimSearchGrant grant,
        bool root,
        bool device
    )
    {
        var registrations = services.GetRequiredService<IServiceProviderIsService>();
        List<string> missing = [];
        var executor = root
            ? typeof(IScimMultiResourceSearch)
            : typeof(IScimIdentitySearch);

        if (grant.Consistency is null
            && !registrations.IsService(executor))
        {
            missing.Add(executor.Name);
        }

        if (services.GetService<ScimSearchRateOptions>()
                ?.GatewayAdmission is null
            && !registrations.IsService(typeof(IScimSearchRateStorage)))
        {
            missing.Add(nameof(IScimSearchRateStorage));
        }

        if (device && !registrations.IsService(typeof(IScimDeviceGrantRevision)))
        {
            missing.Add(nameof(IScimDeviceGrantRevision));
        }

        return missing;
    }

    /// <summary>Gets whether a search of the binding can run.</summary>
    internal static bool CanExecute(
        IServiceProvider services,
        ScimSearchGrant grant,
        bool root,
        bool device
    ) => ValidConsistency(grant)
        && MissingExecution(services, grant, root, device)
            .Count
        == 0;

    /// <summary>Lists the services cursor pagination needs and the host has not registered.</summary>
    internal static string[] MissingCursor(
        IServiceProvider services
    )
    {
        var registrations = services.GetRequiredService<IServiceProviderIsService>();
        Type[] prerequisites =
            [typeof(IScimCursorAuthorization), typeof(IScimCursorStateStore), typeof(IDataProtectionProvider)];

        return prerequisites
            .Where(type => !registrations.IsService(type))
            .Select(type => type.Name)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
