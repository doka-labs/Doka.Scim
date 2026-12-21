namespace Doka.Scim;

internal static class ScimCoreAttributes
{
    internal static ScimAttributeScope Common { get; } = new(
        [
            new ScimAttributeDefinition(
                ScimAttributeNames.Schemas,
                ScimAttributeType.Text,
                description: "Schema URIs applicable to the resource.",
                multiValued: true,
                required: true,
                caseExact: true,
                returned: ScimReturned.Always),
            new ScimAttributeDefinition(
                ScimAttributeNames.Id,
                ScimAttributeType.Text,
                description: "Stable identifier assigned by the service provider.",
                required: true,
                caseExact: true,
                mutability: ScimMutability.ReadOnly,
                returned: ScimReturned.Always,
                uniqueness: ScimUniqueness.Server),
            new ScimAttributeDefinition(
                ScimAttributeNames.ExternalId,
                ScimAttributeType.Text,
                description: "Identifier assigned by the provisioning client for correlation within its domain.",
                caseExact: true),
            new ScimAttributeDefinition(
                ScimAttributeNames.Meta,
                ScimAttributeType.Complex,
                description: "Service-provider metadata about the resource.",
                mutability: ScimMutability.ReadOnly,
                subAttributes:
                [
                    new ScimAttributeDefinition(
                        ScimAttributeNames.ResourceType,
                        ScimAttributeType.Text,
                        description: "Name of the SCIM resource type.",
                        caseExact: true,
                        mutability: ScimMutability.ReadOnly),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Created,
                        ScimAttributeType.DateTime,
                        description: "Time at which the resource was created.",
                        mutability: ScimMutability.ReadOnly),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.LastModified,
                        ScimAttributeType.DateTime,
                        description: "Time of the latest resource modification.",
                        mutability: ScimMutability.ReadOnly),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Location,
                        ScimAttributeType.Reference,
                        description: "URI identifying the resource.",
                        referenceTypes: [ScimReferenceTypes.Uri],
                        mutability: ScimMutability.ReadOnly),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.Version,
                        ScimAttributeType.Text,
                        description: "Version of the resource representation.",
                        caseExact: true,
                        mutability: ScimMutability.ReadOnly),
                ]),
        ],
        false);

    internal static ScimAttributeDefinition Groups { get; } = new(
        ScimAttributeNames.Groups,
        ScimAttributeType.Complex,
        multiValued: true,
        mutability: ScimMutability.ReadOnly,
        description: "Groups to which the resource belongs.",
        subAttributes:
        [
            new ScimAttributeDefinition(
                ScimAttributeNames.Value,
                ScimAttributeType.Text,
                description: "SCIM identifier of the group.",
                caseExact: true,
                mutability: ScimMutability.ReadOnly),
            new ScimAttributeDefinition(
                ScimAttributeNames.Ref,
                ScimAttributeType.Reference,
                description: "URI of the group resource.",
                caseExact: true,
                mutability: ScimMutability.ReadOnly,
                referenceTypes: [ScimResourceTypeNames.Group]),
            new ScimAttributeDefinition(
                ScimAttributeNames.Display,
                ScimAttributeType.Text,
                description: "Human-readable label for the group.",
                caseExact: false,
                mutability: ScimMutability.ReadOnly),
            new ScimAttributeDefinition(
                ScimAttributeNames.Type,
                ScimAttributeType.Text,
                description: "Whether membership is direct or inherited.",
                caseExact: false,
                mutability: ScimMutability.ReadOnly,
                canonicalValues: [ScimCanonicalValues.Direct, ScimCanonicalValues.Indirect]),
        ]);
}
