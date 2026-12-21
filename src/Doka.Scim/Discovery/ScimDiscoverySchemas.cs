namespace Doka.Scim.Discovery;

/// <summary>Defines the read-only discovery resource schemas for SCIM 2.0.</summary>
[PublicAPI]
public static class ScimDiscoverySchemas
{
    private static readonly string[] s_primitiveTypes =
    [
        ScimAttributeTypes.String, ScimAttributeTypes.Boolean, ScimAttributeTypes.Decimal,
        ScimAttributeTypes.Integer, ScimAttributeTypes.DateTime, ScimAttributeTypes.Reference,
        ScimAttributeTypes.Binary,
    ];

    /// <summary>Gets the service provider capability schema, including pagination and security events.</summary>
    public static ScimSchemaDefinition ServiceProviderConfig { get; } = new(
        ScimSchemaUris.ServiceProviderConfig,
        "Service Provider Configuration",
        [
            Reference(ScimAttributeNames.DocumentationUri, "Provider documentation URL.", ScimReferenceTypes.External),
            Capability(ScimAttributeNames.Patch, "Partial resource updates."),
            Complex(
                ScimAttributeNames.Bulk,
                "Bulk request support and limits.",
                true,
                false,
                Supported(),
                Integer(ScimAttributeNames.MaxOperations, "Maximum operations in one bulk request.", true),
                Integer(ScimAttributeNames.MaxPayloadSize, "Maximum bulk request size in bytes.", true)),
            Complex(
                ScimAttributeNames.Filter,
                "Search filter support and result limit.",
                true,
                false,
                Supported(),
                Integer(ScimAttributeNames.MaxResults, "Maximum resources in a search response.", true)),
            Capability(ScimAttributeNames.ChangePassword, "Password change support."),
            Capability(ScimAttributeNames.Sort, "Sorted search result support."),
            Capability(ScimAttributeNames.Etag, "Entity tag support."),
            Complex(
                ScimAttributeNames.AuthenticationSchemes,
                "Authentication methods accepted by this service.",
                true,
                true,
                Text(
                    ScimAttributeNames.Type,
                    "Authentication method identifier.",
                    true,
                    values:
                    [
                        ScimAuthenticationSchemeTypes.OAuth, ScimAuthenticationSchemeTypes.OAuth2,
                        ScimAuthenticationSchemeTypes.OAuthBearerToken, ScimAuthenticationSchemeTypes.HttpBasic,
                        ScimAuthenticationSchemeTypes.HttpDigest,
                    ]),
                Text(ScimAttributeNames.Name, "Authentication method name.", true),
                Text(ScimAttributeNames.Description, "How the authentication method is used.", true),
                Reference(ScimAttributeNames.SpecUri, "Authentication specification URL.", ScimReferenceTypes.External),
                Reference(
                    ScimAttributeNames.DocumentationUri,
                    "Authentication documentation URL.",
                    ScimReferenceTypes.External),
                Boolean(ScimAttributeNames.Primary, "Indicates the preferred authentication method.")),
            Complex(
                ScimAttributeNames.Pagination,
                "Pagination methods and effective limits.",
                false,
                false,
                Boolean(ScimAttributeNames.Cursor, "Supports cursor pagination.", true),
                Boolean(ScimAttributeNames.Index, "Supports index pagination.", true),
                Text(
                    ScimAttributeNames.DefaultPaginationMethod,
                    "Method used when the client omits the pagination method.",
                    values: [ScimPaginationMethods.Cursor, ScimPaginationMethods.Index]),
                Integer(ScimAttributeNames.DefaultPageSize, "Page size when the client omits count."),
                Integer(ScimAttributeNames.MaxPageSize, "Maximum page size."),
                Integer(ScimAttributeNames.CursorTimeout, "Minimum cursor lifetime between requests in seconds.")),
            Complex(
                ScimAttributeNames.SecurityEvents,
                "Security event capabilities.",
                false,
                false,
                Text(
                    ScimAttributeNames.AsyncRequest,
                    "When SCIM requests can complete asynchronously.",
                    values: [ScimAsyncRequestModes.None, ScimAsyncRequestModes.Long, ScimAsyncRequestModes.Request]),
                Text(ScimAttributeNames.EventUris, "Event identifiers the service can deliver.", multiValued: true)),
        ],
        "Available service capabilities.");

    /// <summary>Gets the schema for endpoint and extension declarations.</summary>
    public static ScimSchemaDefinition ResourceType { get; } = new(
        ScimSchemaUris.ResourceType,
        "ResourceType",
        [
            Text(ScimAttributeNames.Id, "Provider identifier of this resource type."),
            Text(
                ScimAttributeNames.Name,
                "Resource type name used in resource metadata.",
                true,
                exact: true,
                uniqueness: ScimUniqueness.Server),
            Text(ScimAttributeNames.Description, "Purpose of this resource type."),
            Reference(
                ScimAttributeNames.Endpoint,
                "Endpoint relative to the service base URL.",
                ScimReferenceTypes.Uri,
                true,
                ScimUniqueness.Server),
            Reference(ScimAttributeNames.Schema, "Base schema identifier.", ScimReferenceTypes.Uri, true),
            Complex(
                ScimAttributeNames.SchemaExtensions,
                "Extensions supported by this resource type.",
                false,
                true,
                Reference(ScimAttributeNames.Schema, "Extension schema identifier.", ScimReferenceTypes.Uri, true),
                Boolean(ScimAttributeNames.Required, "Whether this resource type requires the extension.", true)),
        ],
        "Bindings between resource types, endpoints and their schemas.");

    /// <summary>Gets the schema describing SCIM schemas and their attribute characteristics.</summary>
    public static ScimSchemaDefinition Schema { get; } = new(
        ScimSchemaUris.Schema,
        "Schema",
        [
            new ScimAttributeDefinition(
                ScimAttributeNames.Id,
                ScimAttributeType.Text,
                required: true,
                caseExact: false,
                mutability: ScimMutability.ReadOnly,
                returned: ScimReturned.Always,
                description: "URI identifying this schema."),
            Text(ScimAttributeNames.Name, "Human-readable schema name."),
            Text(ScimAttributeNames.Description, "Purpose of this schema."),
            Complex(
                ScimAttributeNames.Attributes,
                "Attribute definitions.",
                true,
                true,
                [
                    .. DescriptorMembers([.. s_primitiveTypes, ScimAttributeTypes.Complex]),
                    Complex(
                        ScimAttributeNames.SubAttributes,
                        "Members of a complex attribute.",
                        false,
                        true,
                        DescriptorMembers(s_primitiveTypes)),
                ]),
        ],
        "Metadata describing resource attributes.");

    private static ScimAttributeDefinition[] DescriptorMembers(
        string[] types
    ) =>
    [
        Text(ScimAttributeNames.Name, "Declared attribute spelling.", true, exact: true),
        Text(ScimAttributeNames.Type, "SCIM data type.", true, values: types),
        Boolean(ScimAttributeNames.MultiValued, "Whether the attribute can contain multiple values.", true),
        Text(ScimAttributeNames.Description, "Meaning of the attribute.", exact: true),
        Boolean(ScimAttributeNames.Required, "Whether the attribute must have a value.", true),
        Text(ScimAttributeNames.CanonicalValues, "Suggested attribute values.", multiValued: true, exact: true),
        Boolean(ScimAttributeNames.CaseExact, "Whether comparisons distinguish case."),
        Text(
            ScimAttributeNames.Mutability,
            "Permitted modifications.",
            true,
            exact: true,
            values:
            [
                ScimMutabilityValues.ReadOnly, ScimMutabilityValues.ReadWrite, ScimMutabilityValues.Immutable,
                ScimMutabilityValues.WriteOnly,
            ]),
        Text(
            ScimAttributeNames.Returned,
            "When this attribute is returned.",
            true,
            exact: true,
            values:
            [
                ScimReturnedValues.Always, ScimReturnedValues.Never, ScimReturnedValues.Default,
                ScimReturnedValues.Request,
            ]),
        Text(
            ScimAttributeNames.Uniqueness,
            "Scope of uniqueness.",
            exact: true,
            values: [ScimUniquenessValues.None, ScimUniquenessValues.Server, ScimUniquenessValues.Global]),
        Text(
            ScimAttributeNames.ReferenceTypes,
            "Permitted kinds of reference targets.",
            multiValued: true,
            exact: true),
    ];

    private static ScimAttributeDefinition Text(
        string name,
        string description,
        bool required = false,
        bool multiValued = false,
        bool exact = false,
        string[]? values = null,
        ScimUniqueness uniqueness = ScimUniqueness.None
    ) => new(
        name,
        ScimAttributeType.Text,
        multiValued: multiValued,
        required: required,
        caseExact: exact,
        mutability: ScimMutability.ReadOnly,
        uniqueness: uniqueness,
        description: description,
        canonicalValues: values);

    private static ScimAttributeDefinition Boolean(
        string name,
        string description,
        bool required = false
    ) => new(
        name,
        ScimAttributeType.Boolean,
        required: required,
        mutability: ScimMutability.ReadOnly,
        description: description);

    private static ScimAttributeDefinition Integer(
        string name,
        string description,
        bool required = false
    ) => new(
        name,
        ScimAttributeType.WholeNumber,
        required: required,
        mutability: ScimMutability.ReadOnly,
        description: description);

    private static ScimAttributeDefinition Reference(
        string name,
        string description,
        string referenceType,
        bool required = false,
        ScimUniqueness uniqueness = ScimUniqueness.None
    ) => new(
        name,
        ScimAttributeType.Reference,
        required: required,
        caseExact: true,
        mutability: ScimMutability.ReadOnly,
        uniqueness: uniqueness,
        description: description,
        referenceTypes: [referenceType]);

    private static ScimAttributeDefinition Supported() => Boolean(
        ScimAttributeNames.Supported,
        "Whether this capability is available.",
        true);

    private static ScimAttributeDefinition Capability(
        string name,
        string description
    ) => Complex(name, description, true, false, Supported());

    private static ScimAttributeDefinition Complex(
        string name,
        string description,
        bool required,
        bool multiValued,
        params ScimAttributeDefinition[] members
    ) => new(
        name,
        ScimAttributeType.Complex,
        multiValued: multiValued,
        required: required,
        mutability: ScimMutability.ReadOnly,
        description: description,
        subAttributes: members);
}
