namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Identifies independent release policies that can change selected resource bytes for this actor.</summary>
[PublicAPI]
public interface IScimRepresentationDisclosure
{
    /// <summary>
    ///     Returns a nonsecret stable stamp for all credential disclosure decisions in this type and scope. Null
    ///     denotes the absence of an independent release policy.
    /// </summary>
    string? GetRevision(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    );

    /// <summary>Confirms the current recipient may receive this native returnable Device or EndpointApp credential
    /// on the specified resource, in addition to the ordinary object, field and transport authorization.</summary>
    bool CanReleaseNativeCredential(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string schemaId,
        string attribute
    ) => false;
}
