namespace Doka.Scim;

/// <summary>The attribute names of the SCIM resources of RFC 7643, RFC 9865, RFC 9944 and RFC 9967.</summary>
[PublicAPI]
public static class ScimAttributeNames
{
    /// <summary>The schema URIs of a resource or message.</summary>
    public const string Schemas = "schemas";

    /// <summary>The service provider identifier of a resource.</summary>
    public const string Id = "id";

    /// <summary>The client identifier of a resource.</summary>
    public const string ExternalId = "externalId";

    /// <summary>The resource metadata.</summary>
    public const string Meta = "meta";

    /// <summary>The name of the resource type in <c>meta</c>.</summary>
    public const string ResourceType = "resourceType";

    /// <summary>The creation time.</summary>
    public const string Created = "created";

    /// <summary>The time of the last change.</summary>
    public const string LastModified = "lastModified";

    /// <summary>The resource URI.</summary>
    public const string Location = "location";

    /// <summary>The resource version.</summary>
    public const string Version = "version";

    /// <summary>The unique user identifier for authentication.</summary>
    public const string UserName = "userName";

    /// <summary>The components of the user's name.</summary>
    public const string Name = "name";

    /// <summary>The full name or address formatted for display.</summary>
    public const string Formatted = "formatted";

    /// <summary>The last name, a part of <c>name</c>.</summary>
    public const string FamilyName = "familyName";

    /// <summary>The first name, a part of <c>name</c>.</summary>
    public const string GivenName = "givenName";

    /// <summary>The middle names, a part of <c>name</c>.</summary>
    public const string MiddleName = "middleName";

    /// <summary>The prefix such as "Ms.", a part of <c>name</c>.</summary>
    public const string HonorificPrefix = "honorificPrefix";

    /// <summary>The suffix such as "III", a part of <c>name</c>.</summary>
    public const string HonorificSuffix = "honorificSuffix";

    /// <summary>The name shown to end users.</summary>
    public const string DisplayName = "displayName";

    /// <summary>The casual name.</summary>
    public const string NickName = "nickName";

    /// <summary>The online profile URL.</summary>
    public const string ProfileUrl = "profileUrl";

    /// <summary>The job title of the user, such as "Vice President".</summary>
    public const string Title = "title";

    /// <summary>The relationship between the user and the organization.</summary>
    public const string UserType = "userType";

    /// <summary>The preferred written or spoken languages.</summary>
    public const string PreferredLanguage = "preferredLanguage";

    /// <summary>The default location for localization.</summary>
    public const string Locale = "locale";

    /// <summary>The time zone.</summary>
    public const string Timezone = "timezone";

    /// <summary>The administrative status.</summary>
    public const string Active = "active";

    /// <summary>The clear-text password a client assigns. No response returns it.</summary>
    public const string Password = "password";

    /// <summary>The email addresses.</summary>
    public const string Emails = "emails";

    /// <summary>The phone numbers, each preferably an RFC 3966 <c>tel</c> URI.</summary>
    public const string PhoneNumbers = "phoneNumbers";

    /// <summary>The instant messaging addresses.</summary>
    public const string Ims = "ims";

    /// <summary>The photo URLs.</summary>
    public const string Photos = "photos";

    /// <summary>The physical mailing addresses.</summary>
    public const string Addresses = "addresses";

    /// <summary>The groups the user belongs to.</summary>
    public const string Groups = "groups";

    /// <summary>The rights to a thing, object or service that the user has.</summary>
    public const string Entitlements = "entitlements";

    /// <summary>The roles that together describe who the user is, such as "Student".</summary>
    public const string Roles = "roles";

    /// <summary>The X.509 certificates of the user, each as base64 of its DER form.</summary>
    public const string X509Certificates = "x509Certificates";

    /// <summary>The street, house number and further lines of an address.</summary>
    public const string StreetAddress = "streetAddress";

    /// <summary>The city or locality.</summary>
    public const string Locality = "locality";

    /// <summary>The state or region.</summary>
    public const string Region = "region";

    /// <summary>The zip or postal code of an address.</summary>
    public const string PostalCode = "postalCode";

    /// <summary>The country of an address as an ISO 3166-1 alpha-2 code.</summary>
    public const string Country = "country";

    /// <summary>The value of an entry.</summary>
    public const string Value = "value";

    /// <summary>The label of an entry for display.</summary>
    public const string Display = "display";

    /// <summary>The kind of an entry.</summary>
    public const string Type = "type";

    /// <summary>Whether an entry is the preferred one.</summary>
    public const string Primary = "primary";

    /// <summary>The URI of the resource an entry refers to.</summary>
    public const string Ref = "$ref";

    /// <summary>The members of a group.</summary>
    public const string Members = "members";

    /// <summary>The identifier an organization assigns to the person, often by order of hire.</summary>
    public const string EmployeeNumber = "employeeNumber";

    /// <summary>The name of the cost center the user belongs to.</summary>
    public const string CostCenter = "costCenter";

    /// <summary>The name of the organization the user belongs to.</summary>
    public const string Organization = "organization";

    /// <summary>The name of the division the user belongs to.</summary>
    public const string Division = "division";

    /// <summary>The name of the department the user belongs to.</summary>
    public const string Department = "department";

    /// <summary>The manager of the user.</summary>
    public const string Manager = "manager";

    /// <summary>The description of a schema, resource type, attribute or authentication scheme.</summary>
    public const string Description = "description";

    /// <summary>The attributes of a schema.</summary>
    public const string Attributes = "attributes";

    /// <summary>The sub-attributes of a complex attribute.</summary>
    public const string SubAttributes = "subAttributes";

    /// <summary>Whether an attribute is multi-valued.</summary>
    public const string MultiValued = "multiValued";

    /// <summary>Whether an attribute or schema extension is required.</summary>
    public const string Required = "required";

    /// <summary>The suggested values of an attribute.</summary>
    public const string CanonicalValues = "canonicalValues";

    /// <summary>Whether comparisons of an attribute are case sensitive.</summary>
    public const string CaseExact = "caseExact";

    /// <summary>When an attribute may be changed.</summary>
    public const string Mutability = "mutability";

    /// <summary>When an attribute is returned.</summary>
    public const string Returned = "returned";

    /// <summary>How an attribute value must be unique.</summary>
    public const string Uniqueness = "uniqueness";

    /// <summary>The kinds of resources a reference may refer to.</summary>
    public const string ReferenceTypes = "referenceTypes";

    /// <summary>The endpoint of a resource type.</summary>
    public const string Endpoint = "endpoint";

    /// <summary>The base or extension schema URI of a resource type.</summary>
    public const string Schema = "schema";

    /// <summary>The schema extensions of a resource type.</summary>
    public const string SchemaExtensions = "schemaExtensions";

    /// <summary>The URL of the documentation.</summary>
    public const string DocumentationUri = "documentationUri";

    /// <summary>The PATCH configuration.</summary>
    public const string Patch = "patch";

    /// <summary>The Bulk configuration.</summary>
    public const string Bulk = "bulk";

    /// <summary>The filter configuration.</summary>
    public const string Filter = "filter";

    /// <summary>The password change configuration.</summary>
    public const string ChangePassword = "changePassword";

    /// <summary>The sort configuration.</summary>
    public const string Sort = "sort";

    /// <summary>The entity tag configuration.</summary>
    public const string Etag = "etag";

    /// <summary>The supported authentication schemes.</summary>
    public const string AuthenticationSchemes = "authenticationSchemes";

    /// <summary>Whether an operation is supported.</summary>
    public const string Supported = "supported";

    /// <summary>The maximum number of Bulk operations.</summary>
    public const string MaxOperations = "maxOperations";

    /// <summary>The maximum Bulk payload size.</summary>
    public const string MaxPayloadSize = "maxPayloadSize";

    /// <summary>The maximum number of filter results.</summary>
    public const string MaxResults = "maxResults";

    /// <summary>The URL of an authentication scheme specification.</summary>
    public const string SpecUri = "specUri";

    /// <summary>The pagination configuration.</summary>
    public const string Pagination = "pagination";

    /// <summary>Whether cursor pagination is supported.</summary>
    public const string Cursor = "cursor";

    /// <summary>Whether index pagination is supported.</summary>
    public const string Index = "index";

    /// <summary>The pagination method used when the client names none.</summary>
    public const string DefaultPaginationMethod = "defaultPaginationMethod";

    /// <summary>The page size used when the client names none.</summary>
    public const string DefaultPageSize = "defaultPageSize";

    /// <summary>The maximum page size.</summary>
    public const string MaxPageSize = "maxPageSize";

    /// <summary>The minimum lifetime of a cursor.</summary>
    public const string CursorTimeout = "cursorTimeout";

    /// <summary>The security event configuration.</summary>
    public const string SecurityEvents = "securityEvents";

    /// <summary>The asynchronous request support.</summary>
    public const string AsyncRequest = "asyncRequest";

    /// <summary>The security events the service provider can deliver.</summary>
    public const string EventUris = "eventUris";

    /// <summary>The manufacturer usage description URL.</summary>
    public const string MudUrl = "mudUrl";

    /// <summary>The public 48-bit MAC address the manufacturer assigned to a device.</summary>
    public const string DeviceMacAddress = "deviceMacAddress";

    /// <summary>Whether the MAC address is random.</summary>
    public const string IsRandom = "isRandom";

    /// <summary>The addresses a device uses only for broadcasts. They exclude an IRK.</summary>
    public const string SeparateBroadcastAddress = "separateBroadcastAddress";

    /// <summary>The identity resolving key.</summary>
    public const string Irk = "irk";

    /// <summary>The supported protocol versions.</summary>
    public const string VersionSupport = "versionSupport";

    /// <summary>The schema URIs of the pairing method extensions of a Bluetooth LE device.</summary>
    public const string PairingMethods = "pairingMethods";

    /// <summary>The pairing key.</summary>
    public const string Key = "key";

    /// <summary>The out-of-band random number.</summary>
    public const string RandomNumber = "randomNumber";

    /// <summary>The out-of-band confirmation number.</summary>
    public const string ConfirmationNumber = "confirmationNumber";

    /// <summary>The Wi-Fi Easy Connect version.</summary>
    public const string DppVersion = "dppVersion";

    /// <summary>The base64-encoded ECDH public key of a device. It is write-only.</summary>
    public const string BootstrapKey = "bootstrapKey";

    /// <summary>The ways a device can be bootstrapped, such as QR or NFC.</summary>
    public const string BootstrappingMethod = "bootstrappingMethod";

    /// <summary>The alphanumeric serial number of a device.</summary>
    public const string SerialNumber = "serialNumber";

    /// <summary>The global operating classes and channels.</summary>
    public const string ClassChannel = "classChannel";

    /// <summary>The 64-bit Extended Unique Identifier of a Zigbee device.</summary>
    public const string DeviceEui64Address = "deviceEui64Address";

    /// <summary>The FIDO Device Onboard voucher.</summary>
    public const string FdoVoucher = "fdoVoucher";

    /// <summary>The EndpointApps a device is assigned to.</summary>
    public const string Applications = "applications";

    /// <summary>The read-only URL under which applications control devices through the enterprise.</summary>
    public const string DeviceControlEnterpriseEndpoint = "deviceControlEnterpriseEndpoint";

    /// <summary>The read-only URL under which applications receive telemetry through the enterprise.</summary>
    public const string TelemetryEnterpriseEndpoint = "telemetryEnterpriseEndpoint";

    /// <summary>The type of an EndpointApp.</summary>
    public const string ApplicationType = "applicationType";

    /// <summary>The name of an EndpointApp.</summary>
    public const string ApplicationName = "applicationName";

    /// <summary>The token an EndpointApp authenticates with.</summary>
    public const string ClientToken = "clientToken";

    /// <summary>The certificate information of an EndpointApp.</summary>
    public const string CertificateInfo = "certificateInfo";

    /// <summary>The root certificate authority.</summary>
    public const string RootCa = "rootCA";

    /// <summary>The certificate subject name.</summary>
    public const string SubjectName = "subjectName";
}
