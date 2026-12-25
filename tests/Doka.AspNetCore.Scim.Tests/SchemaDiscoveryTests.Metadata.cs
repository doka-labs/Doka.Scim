using Doka.Scim.Discovery;

namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private const string ExampleId = "urn:example:schema:metadata";

    private static readonly ScimSchemaDefinition s_described = new(
        ExampleId,
        "Example",
        [
            new ScimAttributeDefinition(
                "state",
                ScimAttributeType.Text,
                description: "Current state.",
                canonicalValues: ["open"]),
            new ScimAttributeDefinition("flag", ScimAttributeType.Boolean),
            new ScimAttributeDefinition("blob", ScimAttributeType.Binary),
            new ScimAttributeDefinition("quantity", ScimAttributeType.WholeNumber),
            new ScimAttributeDefinition("target", ScimAttributeType.Reference, referenceTypes: ["User"]),
            new ScimAttributeDefinition("hidden", ScimAttributeType.Text),
            new ScimAttributeDefinition(
                "details",
                ScimAttributeType.Complex,
                subAttributes:
                [
                    new ScimAttributeDefinition(
                        "label",
                        ScimAttributeType.Text,
                        description: "A label.",
                        canonicalValues: ["yes"]),
                    new ScimAttributeDefinition("enabled", ScimAttributeType.Boolean),
                    new ScimAttributeDefinition("link", ScimAttributeType.Reference, referenceTypes: ["Group"]),
                    new ScimAttributeDefinition("hidden", ScimAttributeType.Text),
                ]),
        ],
        "Host-defined test schema.");

    private static readonly string[] s_flagMetadata = ["mutability", "required", "returned", "uniqueness"];
    private static readonly string[] s_textMetadata = ["canonicalValues", "caseExact", "uniqueness"];

    // WHY: Each row names the descriptor metadata the caller may not read and the outline the schema keeps: a
    // descriptor that cannot show its required metadata disappears, and a complex attribute without a visible child
    // disappears with it.
    public static TheoryData<string, string[]> WithheldDescriptorMetadata => new()
    {
        {
            "none", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "label.canonicalValues", "name",
                "state.canonicalValues", "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:label",
                "sub:link",
            ]
        },
        {
            "name", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "label.canonicalValues", "state.canonicalValues",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "description", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "details.subAttributes", "flag.mutability=readWrite", "flag.required=False",
                "flag.returned=default", "label.canonicalValues", "name", "state.canonicalValues",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "attributes.canonicalValues", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "label.canonicalValues", "name",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "attributes.description", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:target", "blob.caseExact=True",
                "description", "details.subAttributes", "flag.mutability=readWrite", "flag.required=False",
                "flag.returned=default", "label.canonicalValues", "name", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "attributes.caseExact", [
                "attr:details", "attr:flag", "attr:quantity", "description", "details.subAttributes",
                "flag.mutability=readWrite", "flag.required=False", "flag.returned=default", "label.canonicalValues",
                "name", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "attributes.uniqueness", [
                "attr:blob", "attr:details", "attr:flag", "blob.caseExact=True", "description", "details.subAttributes",
                "flag.mutability=readWrite", "flag.required=False", "flag.returned=default", "label.canonicalValues",
                "name", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "attributes.referenceTypes", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "blob.caseExact=True",
                "description", "details.subAttributes", "flag.mutability=readWrite", "flag.required=False",
                "flag.returned=default", "label.canonicalValues", "name", "state.canonicalValues",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "attributes.subAttributes", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "flag.mutability=readWrite", "flag.required=False",
                "flag.returned=default", "name", "state.canonicalValues", "state.caseExact=False",
                "state.uniqueness=none",
            ]
        },
        {
            "attributes.subAttributes.type", [
                "attr:blob", "attr:flag", "attr:quantity", "attr:state", "attr:target", "blob.caseExact=True",
                "description", "flag.mutability=readWrite", "flag.required=False", "flag.returned=default", "name",
                "state.canonicalValues", "state.caseExact=False", "state.uniqueness=none",
            ]
        },
        {
            "attributes.subAttributes.required", [
                "attr:blob", "attr:flag", "attr:quantity", "attr:state", "attr:target", "blob.caseExact=True",
                "description", "flag.mutability=readWrite", "flag.required=False", "flag.returned=default", "name",
                "state.canonicalValues", "state.caseExact=False", "state.uniqueness=none",
            ]
        },
        {
            "attributes.subAttributes.caseExact", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "name", "state.canonicalValues",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled",
            ]
        },
        {
            "attributes.subAttributes.uniqueness", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "name", "state.canonicalValues",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled",
            ]
        },
        {
            "attributes.subAttributes.description", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "name", "state.canonicalValues",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:link",
            ]
        },
        {
            "attributes.subAttributes.canonicalValues", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "name", "state.canonicalValues",
                "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:label", "sub:link",
            ]
        },
        {
            "attributes.subAttributes.referenceTypes", [
                "attr:blob", "attr:details", "attr:flag", "attr:quantity", "attr:state", "attr:target",
                "blob.caseExact=True", "description", "details.subAttributes", "flag.mutability=readWrite",
                "flag.required=False", "flag.returned=default", "label.canonicalValues", "name",
                "state.canonicalValues", "state.caseExact=False", "state.uniqueness=none", "sub:enabled", "sub:label",
            ]
        },
    };

    [Theory]
    [InlineData("accounts", "urn:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("enterprise", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User")]
    [InlineData("memberships", "urn:ietf:params:scim:schemas:core:2.0:Group")]
    [InlineData("enterprise", "urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig")]
    [InlineData("enterprise", "urn:ietf:params:scim:schemas:core:2.0:ResourceType")]
    [InlineData("enterprise", "urn:ietf:params:scim:schemas:core:2.0:Schema")]
    public async Task GetSchema_IdentifierOfTheInitialRegistry_ReturnsTheSchemaWithThatExactId(
        string actor,
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + Uri.EscapeDataString(id), actor, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(id, Text(body.RootElement, "id"));
        Assert.Equal(
            "urn:ietf:params:scim:schemas:core:2.0:Schema",
            Assert
                .Single(
                    body
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("Schema", Text(body.RootElement, "meta", "resourceType"));
    }

    [Fact]
    public async Task GetSchema_MetaSchema_AllowsComplexAsTopLevelAttributeType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] expected = ["binary", "boolean", "complex", "dateTime", "decimal", "integer", "reference", "string"];

        // Act
        using var response = await GetAsync(
            "Schemas/" + ScimDiscoverySchemas.Schema.Id,
            "enterprise",
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var attributes = AssertSingleNamed(body.RootElement.GetProperty("attributes"), "attributes")
            .GetProperty("subAttributes");

        Assert.Equal(expected, CanonicalTypes(attributes));
    }

    [Fact]
    public async Task GetSchema_MetaSchema_ExcludesComplexFromSubAttributeTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] expected = ["binary", "boolean", "dateTime", "decimal", "integer", "reference", "string"];

        // Act
        using var response = await GetAsync(
            "Schemas/" + ScimDiscoverySchemas.Schema.Id,
            "enterprise",
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var attributes = AssertSingleNamed(body.RootElement.GetProperty("attributes"), "attributes")
            .GetProperty("subAttributes");

        var children = AssertSingleNamed(attributes, "subAttributes")
            .GetProperty("subAttributes");

        Assert.Equal(expected, CanonicalTypes(children));
    }

    [Theory]
    [InlineData("Office", "/OtherOffices")]
    [InlineData("Desk", "/OFFICES")]
    [InlineData("Desk", "/%4Fffices")]
    [InlineData("Desk", "/Offices/Desks")]
    [InlineData("Desk", "/Schemas")]
    [InlineData("Desk", "/Facilities/Floor%00East")]
    public void CreateDiscoveryAccess_SecondTypeViolatesTheCatalogRegistrationRules_ThrowsArgumentException(
        string secondName,
        string secondEndpoint
    )
    {
        // Arrange
        var first = new ScimResourceTypeDefinition("Office", "/Offices", s_described);
        var second = new ScimResourceTypeDefinition(secondName, secondEndpoint, s_described);
        var registry = new ScimSchemaRegistry([s_described]);

        // Act
        var failure = Record.Exception(() => new ScimDiscoveryAccess(
            "tenant",
            "source",
            new Uri("https://scim.example"),
            _ => true,
            (_, _) => true,
            registry,
            [first, second]));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateDiscoveryAccess_TypeUsesAnAlternateDescriptorForARegisteredSchemaId_ThrowsArgumentException(
        bool asBase
    )
    {
        // Arrange
        var alternate = new ScimSchemaDefinition(
            ExampleId,
            "Other",
            [new ScimAttributeDefinition("privateNote", ScimAttributeType.Text)]);

        var type = asBase
            ? new ScimResourceTypeDefinition("Office", "/Offices", alternate)
            : new ScimResourceTypeDefinition(
                "Office",
                "/Offices",
                ScimIdentitySchemas.User,
                [new ScimSchemaExtension(alternate, false)]);

        var registry = new ScimSchemaRegistry([s_described, ScimIdentitySchemas.User]);

        // Act
        var failure = Record.Exception(() => new ScimDiscoveryAccess(
            "tenant",
            "source",
            new Uri("https://scim.example"),
            _ => true,
            (_, _) => true,
            registry,
            [type]));

        // Assert
        Assert.Equal(
            "resourceTypes",
            Assert.IsType<ArgumentException>(failure)
                .ParamName);
    }

    [Theory]
    [InlineData("schemas")]
    [InlineData("id")]
    [InlineData("attributes")]
    [InlineData("attributes.name")]
    [InlineData("attributes.type")]
    [InlineData("attributes.multiValued")]
    [InlineData("attributes.required")]
    [InlineData("attributes.returned")]
    [InlineData("attributes.mutability")]
    public async Task GetSchemas_MandatorySchemaMetadataWithheld_ListsNoSchema(
        string withheld
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await GetAsync("Schemas", "metadata-" + withheld, cancellationToken);
        using var body = await BodyAsync(list, cancellationToken);

        // Assert
        Assert.Equal(
            0,
            body
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Empty(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Theory]
    [InlineData("schemas")]
    [InlineData("id")]
    [InlineData("attributes")]
    [InlineData("attributes.name")]
    [InlineData("attributes.type")]
    [InlineData("attributes.multiValued")]
    [InlineData("attributes.required")]
    [InlineData("attributes.returned")]
    [InlineData("attributes.mutability")]
    public async Task GetSchema_MandatorySchemaMetadataWithheld_Returns404WithoutContentLocation(
        string withheld
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var item = await GetAsync("Schemas/" + ExampleId, "metadata-" + withheld, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, item.StatusCode);
        Assert.Null(item.Content.Headers.ContentLocation);
    }

    [Theory]
    [InlineData("meta")]
    [InlineData("meta.location")]
    public async Task GetSchema_LocationMetadataWithheld_ReturnsTheSchemaWithoutAnyLocation(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var read = await GetAsync("Schemas/" + ExampleId, "metadata-" + field, cancellationToken);
        using var body = await BodyAsync(read, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Null(read.Content.Headers.ContentLocation);
        Assert.Equal(ExampleId, Text(body.RootElement, "id"));
        Assert.False(HasLocation(body.RootElement));
    }

    [Theory]
    [InlineData("meta")]
    [InlineData("meta.location")]
    public async Task GetSchemas_LocationMetadataWithheld_ListsTheSchemaWithoutAnyLocation(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var read = await GetAsync("Schemas", "metadata-" + field, cancellationToken);
        using var body = await BodyAsync(read, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Null(read.Content.Headers.ContentLocation);
        var item = Assert.Single(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(ExampleId, Text(item, "id"));
        Assert.False(HasLocation(item));
    }

    private static bool HasLocation(
        JsonElement resource
    ) => resource.TryGetProperty("meta", out var meta) && meta.TryGetProperty("location", out _);

    [Theory]
    [InlineData("meta")]
    [InlineData("meta.location")]
    public async Task HeadSchema_LocationMetadataWithheld_Returns200WithoutContentLocationOrBody(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var head = await SendAsync(
            HttpMethod.Head,
            "Schemas/" + ExampleId,
            "metadata-" + field,
            cancellationToken);

        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Null(head.Content.Headers.ContentLocation);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("meta")]
    [InlineData("meta.location")]
    public async Task GetSchema_LocationMetadataWithheldWithIfNoneMatchAny_Returns304WithoutContentLocation(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Get,
            "Schemas/" + ExampleId,
            "metadata-" + field,
            "*",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentLocation);
    }

    private static string?[] CanonicalTypes(
        JsonElement descriptors
    ) => AssertSingleNamed(descriptors, "type")
        .GetProperty("canonicalValues")
        .EnumerateArray()
        .Select(value => value.GetString())
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    [Theory]
    [MemberData(nameof(WithheldDescriptorMetadata))]
    public async Task GetSchema_OptionalDescriptorMetadataWithheld_OmitsOnlyTheAffectedDescriptors(
        string withheld,
        string[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + ExampleId, "metadata-" + withheld, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, DescriptorOutline(body.RootElement));
    }

    /// <summary>
    /// Lists the descriptor names and the metadata values of the example schema that the metadata cases compare.
    /// </summary>
    private static string[] DescriptorOutline(
        JsonElement schema
    )
    {
        List<string> facts = [];
        foreach (var member in new[] { "name", "description" })
        {
            if (schema.TryGetProperty(member, out _))
            {
                facts.Add(member);
            }
        }

        foreach (var attribute in schema
            .GetProperty("attributes")
            .EnumerateArray())
        {
            var name = DescriptorName(attribute);
            facts.Add("attr:" + name);
            facts.AddRange(MetadataFacts(name, attribute));
            if (attribute.TryGetProperty("subAttributes", out var children))
            {
                facts.Add(name + ".subAttributes");
                foreach (var child in children.EnumerateArray())
                {
                    var childName = DescriptorName(child);
                    facts.Add("sub:" + childName);
                    if (child.TryGetProperty("canonicalValues", out _))
                    {
                        facts.Add(childName + ".canonicalValues");
                    }
                }
            }
        }

        return facts
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static string DescriptorName(
        JsonElement descriptor
    ) => descriptor
            .GetProperty("name")
            .GetString()
        ?? throw new InvalidOperationException("A descriptor has no name.");

    private static string[] MetadataFacts(
        string name,
        JsonElement descriptor
    )
    {
        var members = name switch
        {
            "flag" => s_flagMetadata,
            "blob" or "state" => s_textMetadata,
            _ => [],
        };

        return members
            .Where(member => descriptor.TryGetProperty(member, out _))
            .Select(member => member == "canonicalValues"
                ? name + ".canonicalValues"
                : name + "." + member + "=" + descriptor.GetProperty(member))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static ScimDiscoveryAccess MetadataGrant(
        Uri serviceBase,
        string withheld
    ) => new(
        "tenant",
        "source",
        serviceBase,
        schema => schema.Id == ExampleId,
        (schema, path) => schema.Id == ExampleId
            ? path is not ("hidden" or "details.hidden")
            : schema == ScimDiscoverySchemas.Schema && path != withheld,
        registry: new ScimSchemaRegistry([s_described]));

    [Fact]
    public async Task GetSchema_AttributesDeclaredWithoutADescription_PublishNoDescriptionMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + ExampleId, "metadata-none", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var attributes = body.RootElement.GetProperty("attributes");
        var enabled = AssertSingleNamed(
            AssertSingleNamed(attributes, "details")
                .GetProperty("subAttributes"),
            "enabled");

        Assert.False(
            AssertSingleNamed(attributes, "flag")
                .TryGetProperty("description", out _));

        Assert.False(enabled.TryGetProperty("description", out _));
        Assert.Equal("Current state.", Text(AssertSingleNamed(attributes, "state"), "description"));
    }
}
