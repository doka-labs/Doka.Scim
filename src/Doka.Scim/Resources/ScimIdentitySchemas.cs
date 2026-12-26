namespace Doka.Scim;

/// <summary>Standard schema definitions for accounts, groups and enterprise profile data.</summary>
[PublicAPI]
public static class ScimIdentitySchemas
{
    internal static ScimAttributeDefinition CertificateValue { get; } = new(
        ScimAttributeNames.Value,
        ScimAttributeType.Binary,
        caseExact: true,
        description: "DER-encoded X.509 certificate represented in base64.");

    /// <summary>The base User schema.</summary>
    public static ScimSchemaDefinition User { get; } = new(
        ScimSchemaUris.User,
        "User",
        [
            new ScimAttributeDefinition(
                ScimAttributeNames.UserName,
                ScimAttributeType.Text,
                required: true,
                caseExact: false,
                uniqueness: ScimUniqueness.Server,
                description: "Account name unique within the provisioning domain."),
            new ScimAttributeDefinition(
                ScimAttributeNames.Name,
                ScimAttributeType.Complex,
                description: "Components of the user's personal name.",
                subAttributes:
                [
                    Text(ScimAttributeNames.Formatted, "Complete personal name formatted for presentation."),
                    Text(ScimAttributeNames.FamilyName, "Family name of the user."),
                    Text(ScimAttributeNames.GivenName, "Given name of the user."),
                    Text(ScimAttributeNames.MiddleName, "Middle name or names of the user."),
                    Text(ScimAttributeNames.HonorificPrefix, "Title preceding the personal name."),
                    Text(ScimAttributeNames.HonorificSuffix, "Honorific following the personal name."),
                ]),
            Text(ScimAttributeNames.DisplayName, "Name used when displaying the user."),
            Text(ScimAttributeNames.NickName, "Informal name used to address the user."),
            new ScimAttributeDefinition(
                ScimAttributeNames.ProfileUrl,
                ScimAttributeType.Reference,
                caseExact: true,
                description: "URI of the user's online profile.",
                referenceTypes: [ScimReferenceTypes.External]),
            Text(ScimAttributeNames.Title, "Professional title of the user."),
            Text(
                ScimAttributeNames.UserType,
                "Classification of the relationship between the user and the organization."),
            Text(
                ScimAttributeNames.PreferredLanguage,
                "Language preferences in HTTP Accept-Language field-value format."),
            Text(ScimAttributeNames.Locale, "Default locale expressed as a BCP 47 language tag."),
            Text(ScimAttributeNames.Timezone, "Time zone identifier from the IANA Time Zone Database."),
            new ScimAttributeDefinition(
                ScimAttributeNames.Active,
                ScimAttributeType.Boolean,
                description: "Administrative account status."),
            new ScimAttributeDefinition(
                ScimAttributeNames.Password,
                ScimAttributeType.Text,
                caseExact: true,
                mutability: ScimMutability.WriteOnly,
                returned: ScimReturned.Never,
                description: "Credential accepted during provisioning."),
            Values(
                ScimAttributeNames.Emails,
                "Email addresses at which the user can be reached.",
                Text(ScimAttributeNames.Value, "Email address."),
                [ScimCanonicalValues.Work, ScimCanonicalValues.Home, ScimCanonicalValues.Other]),
            Values(
                ScimAttributeNames.PhoneNumbers,
                "Telephone numbers at which the user can be reached.",
                Text(ScimAttributeNames.Value, "Telephone number, preferably in RFC 3966 telephone URI format."),
                [
                    ScimCanonicalValues.Work, ScimCanonicalValues.Home, ScimCanonicalValues.Mobile,
                    ScimCanonicalValues.Fax, ScimCanonicalValues.Pager, ScimCanonicalValues.Other,
                ]),
            Values(
                ScimAttributeNames.Ims,
                "Instant messaging addresses for the user.",
                Text(ScimAttributeNames.Value, "Address of the instant messaging account."),
                [
                    ScimCanonicalValues.Aim, ScimCanonicalValues.Gtalk, ScimCanonicalValues.Icq,
                    ScimCanonicalValues.Xmpp, ScimCanonicalValues.Msn, ScimCanonicalValues.Skype,
                    ScimCanonicalValues.Qq, ScimCanonicalValues.Yahoo, ScimCanonicalValues.Other,
                ]),
            Values(
                ScimAttributeNames.Photos,
                "Photographs of the user.",
                new ScimAttributeDefinition(
                    ScimAttributeNames.Value,
                    ScimAttributeType.Reference,
                    caseExact: true,
                    description: "URI of the image file depicting the user.",
                    referenceTypes: [ScimReferenceTypes.External]),
                [ScimCanonicalValues.Photo, ScimCanonicalValues.Thumbnail]),
            new ScimAttributeDefinition(
                ScimAttributeNames.Addresses,
                ScimAttributeType.Complex,
                multiValued: true,
                description: "Postal addresses associated with the user.",
                subAttributes:
                [
                    Text(ScimAttributeNames.Formatted, "Mailing address formatted for display or delivery."),
                    Text(
                        ScimAttributeNames.StreetAddress,
                        "Street address, including building, street and delivery details."),
                    Text(ScimAttributeNames.Locality, "City or locality of the address."),
                    Text(ScimAttributeNames.Region, "State, province or region of the address."),
                    Text(ScimAttributeNames.PostalCode, "Postal or ZIP code of the address."),
                    Text(ScimAttributeNames.Country, "Country in ISO 3166-1 alpha-2 format."),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Type,
                        ScimAttributeType.Text,
                        caseExact: false,
                        description: "Classification of the address, such as a work or home address.",
                        canonicalValues:
                        [ScimCanonicalValues.Work, ScimCanonicalValues.Home, ScimCanonicalValues.Other]),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Primary,
                        ScimAttributeType.Boolean,
                        description: "Whether this is the preferred entry of this collection."),
                ]),
            ScimCoreAttributes.Groups,
            Values(
                ScimAttributeNames.Entitlements,
                "Entitlements held by the user.",
                Text(ScimAttributeNames.Value, "Entitlement associated with this entry."),
                []),
            Values(
                ScimAttributeNames.Roles,
                "Roles assigned to the user.",
                Text(ScimAttributeNames.Value, "Role associated with this entry."),
                []),
            Values(
                ScimAttributeNames.X509Certificates,
                "X.509 certificates associated with the user.",
                CertificateValue,
                []),
        ],
        "Provisioned user account.");

    /// <summary>
    ///     The base Group schema with memberships for accounts, nested groups, devices and endpoint applications.
    /// </summary>
    public static ScimSchemaDefinition Group { get; } = new(
        ScimSchemaUris.Group,
        "Group",
        [
            new ScimAttributeDefinition(
                ScimAttributeNames.DisplayName,
                ScimAttributeType.Text,
                required: true,
                caseExact: false,
                description: "Name used to display the group."),
            new ScimAttributeDefinition(
                ScimAttributeNames.Members,
                ScimAttributeType.Complex,
                description: "Resources that are members of this group.",
                multiValued: true,
                subAttributes:
                [
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Value,
                        ScimAttributeType.Text,
                        caseExact: true,
                        description: "SCIM resource identifier of the member.",
                        mutability: ScimMutability.Immutable),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Ref,
                        ScimAttributeType.Reference,
                        caseExact: true,
                        mutability: ScimMutability.Immutable,
                        description: "URI of the member resource.",
                        referenceTypes:
                        [
                            ScimResourceTypeNames.User, ScimResourceTypeNames.Group, ScimResourceTypeNames.Device,
                            ScimResourceTypeNames.EndpointApp,
                        ]),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Type,
                        ScimAttributeType.Text,
                        caseExact: false,
                        mutability: ScimMutability.Immutable,
                        description: "Resource type of the member.",
                        canonicalValues:
                        [
                            ScimResourceTypeNames.User, ScimResourceTypeNames.Group, ScimResourceTypeNames.Device,
                            ScimResourceTypeNames.EndpointApp,
                        ]),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Display,
                        ScimAttributeType.Text,
                        description: "Human-readable label for the member.",
                        caseExact: false,
                        mutability: ScimMutability.Immutable),
                ]),
        ],
        "Group of SCIM resources.");

    /// <summary>The Enterprise User extension.</summary>
    public static ScimSchemaDefinition EnterpriseUser { get; } = new(
        ScimSchemaUris.EnterpriseUser,
        "EnterpriseUser",
        [
            Text(ScimAttributeNames.EmployeeNumber, "Employee identifier assigned by the organization."),
            Text(ScimAttributeNames.CostCenter, "Name of the cost center associated with the user."),
            Text(ScimAttributeNames.Organization, "Name of the organization associated with the user."),
            Text(ScimAttributeNames.Division, "Name of the organizational division."),
            Text(ScimAttributeNames.Department, "Name of the organizational department."),
            new ScimAttributeDefinition(
                ScimAttributeNames.Manager,
                ScimAttributeType.Complex,
                description: "The user who manages this user within the organization.",
                subAttributes:
                [
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Value,
                        ScimAttributeType.Text,
                        caseExact: true,
                        description: "SCIM User identifier of the manager."),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Ref,
                        ScimAttributeType.Reference,
                        caseExact: true,
                        description: "URI of the manager's SCIM User resource.",
                        referenceTypes: [ScimResourceTypeNames.User]),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.DisplayName,
                        ScimAttributeType.Text,
                        caseExact: false,
                        description: "Display name of the user's manager.",
                        mutability: ScimMutability.ReadOnly),
                ]),
        ],
        "Enterprise attributes of a user account.");

    private static ScimAttributeDefinition Text(
        string name,
        string description
    ) => new(name, ScimAttributeType.Text, caseExact: false, description: description);

    private static ScimAttributeDefinition Values(
        string name,
        string description,
        ScimAttributeDefinition value,
        string[] types
    ) => new(
        name,
        ScimAttributeType.Complex,
        multiValued: true,
        description: description,
        subAttributes:
        [
            value,
            new ScimAttributeDefinition(
                ScimAttributeNames.Display,
                ScimAttributeType.Text,
                caseExact: false,
                mutability: ScimMutability.ReadWrite,
                description: "Human-readable label for this entry."),
            new ScimAttributeDefinition(
                ScimAttributeNames.Type,
                ScimAttributeType.Text,
                caseExact: false,
                description: "Classification of this entry within the collection.",
                canonicalValues: types),
            new ScimAttributeDefinition(
                ScimAttributeNames.Primary,
                ScimAttributeType.Boolean,
                description: "Whether this is the preferred entry of this collection."),
        ]);
}
