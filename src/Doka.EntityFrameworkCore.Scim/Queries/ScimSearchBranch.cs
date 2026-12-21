namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimSearchBranch(
    string Key,
    ScimIdentitySearchRequest Request,
    ScimSearchFieldVariant? Variant
);
