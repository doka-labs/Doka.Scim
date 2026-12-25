namespace Doka.Scim.Protocol.Provisioning;

public sealed partial class ScimMemberAgreement
{
    /// <summary>Finds the mirroring agreement of the caller for the resource type, or none.</summary>
    /// <remarks>WHY: The host's authority is asked only while a mirroring agreement is registered.</remarks>
    internal static ScimMemberAgreement? Mirroring(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string tenant,
        string source,
        ScimResourceTypeDefinition type
    ) => services
            .GetServices<ScimMemberAgreement>()
            .Any(registered => registered.MirrorInResponses)
        && Find(services, caller, tenant, source, type) is ({ MirrorInResponses: true } agreement, _)
            ? agreement
            : null;

    /// <summary>Reads the recorded carriers for a response to a mirroring caller, or returns null.</summary>
    /// <remarks>Dispose the result when the response is written.</remarks>
    internal static async Task<ScimMemberCarriers?> CarriersAsync(
        IScimMemberCarrierStore? store,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken
    )
    {
        if (access.MemberMirror is not { } mirror
            || ids.Count == 0)
        {
            return null;
        }

        var carriers = store
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The member carriers are unavailable.");

        return await carriers
            .ReadCarriersAsync(access.Scope, type, mirror.ClientId, ids, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the recorded carriers of one resource for a response to a mirroring caller, or null.</summary>
    internal static Task<ScimMemberCarriers?> CarriersAsync(
        IScimMemberCarrierStore? store,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot snapshot,
        CancellationToken cancellationToken
    ) => CarriersAsync(
        store,
        access,
        type,
        snapshot.Resource.ValueKind == JsonValueKind.Object
        && snapshot.Resource.TryGetProperty(ScimAttributeNames.Id, out var id)
        && id.GetString() is { } value
            ? [value]
            : [],
        cancellationToken);

    /// <summary>Builds what a write of the mirroring client asks the store to record.</summary>
    internal ScimMemberCarrierWrite CarrierWrite(
        IEnumerable<ScimMemberCarrierLocator> locators,
        bool preserveElements
    ) => new(
        ClientId,
        locators,
        Rules
            .SelectMany(rule => rule.Element is { } element
                ? new[]
                {
                    (rule.ElementSelector,
                        Agreed: new ScimAgreedElement(
                            rule.TargetPath.Schema,
                            element.Name,
                            rule.Target.FixedValues,
                            element.Value)),
                }
                : [])
            .GroupBy(item => item.ElementSelector, StringComparer.Ordinal)
            .Select(group => group.First()
                .Agreed)
            .ToArray(),
        Rules
            .Select(rule => rule.Key)
            .ToArray(),
        preserveElements);
}
