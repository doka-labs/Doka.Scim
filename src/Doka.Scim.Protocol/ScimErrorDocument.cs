namespace Doka.Scim.Protocol;

/// <summary>Builds the SCIM error document of RFC 7644 section 3.12 that the HTTP channel answers with.</summary>
internal static class ScimErrorDocument
{
    /// <summary>Creates the error document for the status, detail and optional SCIM error keyword.</summary>
    internal static JsonObject Create(
        int status,
        string detail,
        string? scimType
    )
    {
        var error = new JsonObject
        {
            [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.Error),
            [ScimMessageMembers.Status] = status.ToString(CultureInfo.InvariantCulture),
            [ScimMessageMembers.Detail] = detail,
        };

        if (scimType is not null)
        {
            error[ScimMessageMembers.ScimType] = scimType;
        }

        return error;
    }
}
