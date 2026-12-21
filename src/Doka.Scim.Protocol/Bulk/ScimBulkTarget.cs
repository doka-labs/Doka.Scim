namespace Doka.Scim.Protocol.Bulk;

internal readonly record struct ScimBulkTarget(
    string ResourceId,
    string Location
);
