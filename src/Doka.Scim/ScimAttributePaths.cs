namespace Doka.Scim;

/// <summary>The sub-attribute paths of RFC 7643, RFC 9865, RFC 9944 and RFC 9967 that the library reads.</summary>
[PublicAPI]
public static class ScimAttributePaths
{
    /// <summary>The <c>meta.resourceType</c> sub-attribute.</summary>
    public const string MetaResourceType = ScimAttributeNames.Meta + "." + ScimAttributeNames.ResourceType;

    /// <summary>The <c>meta.created</c> sub-attribute.</summary>
    public const string MetaCreated = ScimAttributeNames.Meta + "." + ScimAttributeNames.Created;

    /// <summary>The <c>meta.lastModified</c> sub-attribute.</summary>
    public const string MetaLastModified = ScimAttributeNames.Meta + "." + ScimAttributeNames.LastModified;

    /// <summary>The <c>meta.location</c> sub-attribute.</summary>
    public const string MetaLocation = ScimAttributeNames.Meta + "." + ScimAttributeNames.Location;

    /// <summary>The <c>meta.version</c> sub-attribute.</summary>
    public const string MetaVersion = ScimAttributeNames.Meta + "." + ScimAttributeNames.Version;

    /// <summary>The <c>manager.value</c> sub-attribute.</summary>
    public const string ManagerValue = ScimAttributeNames.Manager + "." + ScimAttributeNames.Value;

    /// <summary>The <c>manager.$ref</c> sub-attribute.</summary>
    public const string ManagerRef = ScimAttributeNames.Manager + "." + ScimAttributeNames.Ref;

    /// <summary>The <c>manager.displayName</c> sub-attribute.</summary>
    public const string ManagerDisplayName = ScimAttributeNames.Manager + "." + ScimAttributeNames.DisplayName;

    /// <summary>The <c>emails.value</c> sub-attribute.</summary>
    public const string EmailsValue = ScimAttributeNames.Emails + "." + ScimAttributeNames.Value;

    /// <summary>The <c>emails.type</c> sub-attribute.</summary>
    public const string EmailsType = ScimAttributeNames.Emails + "." + ScimAttributeNames.Type;

    /// <summary>The <c>members.value</c> sub-attribute.</summary>
    public const string MembersValue = ScimAttributeNames.Members + "." + ScimAttributeNames.Value;

    /// <summary>The <c>members.$ref</c> sub-attribute.</summary>
    public const string MembersRef = ScimAttributeNames.Members + "." + ScimAttributeNames.Ref;

    /// <summary>The <c>x509Certificates.value</c> sub-attribute.</summary>
    public const string X509CertificatesValue = ScimAttributeNames.X509Certificates + "." + ScimAttributeNames.Value;

    /// <summary>The <c>applications.value</c> sub-attribute.</summary>
    public const string ApplicationsValue = ScimAttributeNames.Applications + "." + ScimAttributeNames.Value;

    /// <summary>The <c>applications.$ref</c> sub-attribute.</summary>
    public const string ApplicationsRef = ScimAttributeNames.Applications + "." + ScimAttributeNames.Ref;

    /// <summary>The <c>certificateInfo.subjectName</c> sub-attribute.</summary>
    public const string CertificateInfoSubjectName =
        ScimAttributeNames.CertificateInfo + "." + ScimAttributeNames.SubjectName;

    /// <summary>The <c>certificateInfo.rootCA</c> sub-attribute.</summary>
    public const string CertificateInfoRootCa = ScimAttributeNames.CertificateInfo + "." + ScimAttributeNames.RootCa;

    /// <summary>The <c>authenticationSchemes.specUri</c> sub-attribute.</summary>
    public const string AuthenticationSchemesSpecUri =
        ScimAttributeNames.AuthenticationSchemes + "." + ScimAttributeNames.SpecUri;

    /// <summary>The <c>authenticationSchemes.documentationUri</c> sub-attribute.</summary>
    public const string AuthenticationSchemesDocumentationUri =
        ScimAttributeNames.AuthenticationSchemes + "." + ScimAttributeNames.DocumentationUri;

    /// <summary>The <c>authenticationSchemes.primary</c> sub-attribute.</summary>
    public const string AuthenticationSchemesPrimary =
        ScimAttributeNames.AuthenticationSchemes + "." + ScimAttributeNames.Primary;

    /// <summary>The <c>pagination.defaultPaginationMethod</c> sub-attribute.</summary>
    public const string PaginationDefaultPaginationMethod =
        ScimAttributeNames.Pagination + "." + ScimAttributeNames.DefaultPaginationMethod;

    /// <summary>The <c>pagination.defaultPageSize</c> sub-attribute.</summary>
    public const string PaginationDefaultPageSize =
        ScimAttributeNames.Pagination + "." + ScimAttributeNames.DefaultPageSize;

    /// <summary>The <c>pagination.maxPageSize</c> sub-attribute.</summary>
    public const string PaginationMaxPageSize = ScimAttributeNames.Pagination + "." + ScimAttributeNames.MaxPageSize;

    /// <summary>The <c>pagination.cursorTimeout</c> sub-attribute.</summary>
    public const string PaginationCursorTimeout =
        ScimAttributeNames.Pagination + "." + ScimAttributeNames.CursorTimeout;

    /// <summary>The <c>securityEvents.asyncRequest</c> sub-attribute.</summary>
    public const string SecurityEventsAsyncRequest =
        ScimAttributeNames.SecurityEvents + "." + ScimAttributeNames.AsyncRequest;

    /// <summary>The <c>securityEvents.eventUris</c> sub-attribute.</summary>
    public const string SecurityEventsEventUris =
        ScimAttributeNames.SecurityEvents + "." + ScimAttributeNames.EventUris;

    /// <summary>The <c>schemaExtensions.schema</c> sub-attribute.</summary>
    public const string SchemaExtensionsSchema = ScimAttributeNames.SchemaExtensions + "." + ScimAttributeNames.Schema;

    /// <summary>The <c>schemaExtensions.required</c> sub-attribute.</summary>
    public const string SchemaExtensionsRequired =
        ScimAttributeNames.SchemaExtensions + "." + ScimAttributeNames.Required;
}
