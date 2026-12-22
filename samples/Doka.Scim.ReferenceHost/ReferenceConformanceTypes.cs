namespace Doka.Scim.ReferenceHost;

/// <summary>
///     The optional resource types with a required schema extension (RFC 7643 section 6), mounted by
/// <c>Scim:ConformanceTypes</c>: <c>TestResource</c> mounts the TestResource type of the scim2/test-suite tester,
/// <c>true</c> also Group with a required conformance extension, the only types whose required extensions
///     scim-validator checks.
/// </summary>
/// <remarks>
///     The TestResource schema mirrors the tester's own test server, which covers attribute types, mutability,
///     returned and uniqueness combinations that User and Group do not reach.
///     https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/testserver/schema.go
/// </remarks>
internal static class ReferenceConformanceTypes
{
    private const string SchemaId = "urn:ietf:params:scim:schemas:test:2.0:TestResource";
    private const string ExtensionId = "urn:ietf:params:scim:schemas:extension:test:2.0:TestResource";
    private const string GroupExtensionId = "urn:example:scim:schemas:extension:conformance:2.0:Group";

    /// <summary>Gets Group with a required extension whose one attribute is required as well.</summary>
    private static ScimResourceTypeDefinition Group { get; } = new(
        ScimIdentityResourceTypes.Group.Name,
        ScimIdentityResourceTypes.Group.Endpoint,
        ScimIdentitySchemas.Group,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    GroupExtensionId,
                    "Conformance",
                    [new ScimAttributeDefinition("costCenter", ScimAttributeType.Text, required: true)]),
                true),
        ])
    {
        Description = ScimIdentityResourceTypes.Group.Description,
    };

    private static ScimResourceTypeDefinition TestResource { get; } = new(
        "TestResource",
        "/TestResources",
        new ScimSchemaDefinition(SchemaId, "TestResource", Attributes()),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    ExtensionId,
                    "TestExtension",
                    [
                        new ScimAttributeDefinition("extString", ScimAttributeType.Text),
                        new ScimAttributeDefinition("extRequired", ScimAttributeType.Text, required: true),
                        new ScimAttributeDefinition("extInteger", ScimAttributeType.WholeNumber),
                    ]),
                true),
        ])
    {
        Description = "Synthetic resource for compliance testing",
    };

    /// <summary>
    ///     Returns the mounted types: the reference types; with <c>Scim:ConformanceTypes</c> set to
    /// <c>TestResource</c> also TestResource; with <c>true</c> the reference User, Group with its required extension,
    ///     and TestResource.
    /// </summary>
    internal static IReadOnlyList<ScimResourceTypeDefinition> Catalog(
        IConfiguration configuration,
        IReadOnlyList<ScimResourceTypeDefinition> types
    ) => configuration["Scim:ConformanceTypes"] switch
    {
        null or "false" or "False" => types,
        "TestResource" => [.. types, TestResource],
        "true" or "True" => types
            .Select(type => type.Name == Group.Name
                ? Group
                : type)
            .Append(TestResource)
            .ToArray(),
        _ => throw new InvalidOperationException("Scim:ConformanceTypes expects true, false or TestResource."),
    };

    private static ScimAttributeDefinition[] Attributes() =>
    [
        new("identifier", ScimAttributeType.Text, required: true, uniqueness: ScimUniqueness.Server),
        new("caseExactString", ScimAttributeType.Text, caseExact: true),
        new("caseInsensitiveString", ScimAttributeType.Text),
        new("integerAttr", ScimAttributeType.WholeNumber),
        new("booleanAttr", ScimAttributeType.Boolean),
        new("dateTimeAttr", ScimAttributeType.DateTime),
        new("binaryAttr", ScimAttributeType.Binary),
        new("referenceAttr", ScimAttributeType.Reference, referenceTypes: ["uri"]),
        new("readOnlyAttr", ScimAttributeType.Text, mutability: ScimMutability.ReadOnly),
        new("immutableAttr", ScimAttributeType.Text, mutability: ScimMutability.Immutable),
        new(
            "writeOnlyAttr",
            ScimAttributeType.Text,
            mutability: ScimMutability.WriteOnly,
            returned: ScimReturned.Never),
        new("requestOnlyAttr", ScimAttributeType.Text, returned: ScimReturned.Request),
        new("alwaysReturnedAttr", ScimAttributeType.Text, returned: ScimReturned.Always),
        new("multiStrings", ScimAttributeType.Text, multiValued: true),
        new(
            "complexAttr",
            ScimAttributeType.Complex,
            subAttributes:
            [
                new ScimAttributeDefinition("sub1", ScimAttributeType.Text),
                new ScimAttributeDefinition("sub2", ScimAttributeType.WholeNumber),
                new ScimAttributeDefinition("sub3", ScimAttributeType.Boolean),
            ]),
        new(
            "multiComplex",
            ScimAttributeType.Complex,
            multiValued: true,
            subAttributes:
            [
                new ScimAttributeDefinition("value", ScimAttributeType.Text),
                new ScimAttributeDefinition("type", ScimAttributeType.Text),
                new ScimAttributeDefinition("primary", ScimAttributeType.Boolean),
            ]),
        new("uniqueString", ScimAttributeType.Text, uniqueness: ScimUniqueness.Server),
    ];
}
