namespace Doka.AspNetCore.Scim.Hosting;

internal sealed record ScimMappedFeatures(
    bool AsyncAccepted,
    bool ResourceValidators
);
