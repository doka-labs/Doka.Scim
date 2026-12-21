namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Checks an explicit administrative policy change at its exact tenant, source, target and mapping.</summary>
[PublicAPI]
public delegate bool ScimDeliveryPolicyGrant(
    ScimProvisioningScope administrator,
    string target,
    string mapping,
    string resourceType
);
