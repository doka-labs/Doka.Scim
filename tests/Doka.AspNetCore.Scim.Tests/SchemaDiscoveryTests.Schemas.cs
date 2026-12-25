namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    [Fact]
    public async Task GetSchema_ExactGrantedIdentifier_ReturnsTheSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + ScimIdentitySchemas.User.Id, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ScimIdentitySchemas.User.Id, Text(body.RootElement, "id"));
    }

    [Theory]
    [InlineData("URN:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("urn:IETF:params:scim:schemas:core:2.0:User")]
    public async Task GetSchema_UrnWithAnotherCaseInPrefixOrNamespace_ReturnsTheSchemaUnderItsOwnIdentifier(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + id, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ScimIdentitySchemas.User.Id, Text(body.RootElement, "id"));
    }

    [Theory]
    [InlineData("accounts", "user")]
    [InlineData("memberships", "User")]
    public async Task GetSchema_IdentifierInOtherCaseOrWithoutGrant_Returns404WithoutContentLocation(
        string actor,
        string suffix
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = "Schemas/urn:ietf:params:scim:schemas:core:2.0:" + suffix;

        // Act
        using var response = await GetAsync(path, actor, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("404", Text(body.RootElement, "status"));
        Assert.Null(response.Content.Headers.ContentLocation);
    }

    [Theory]
    [InlineData("/alias/schema", "urn:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("/alias/type", "User")]
    public async Task GetDiscoveryItem_PathRewrittenByHostRouting_ReturnsTheRoutedItem(
        string alias,
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(alias, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(id, Text(body.RootElement, "id"));
    }

    [Theory]
    [InlineData("/alias/schema")]
    [InlineData("/alias/type")]
    public async Task GetDiscoveryItem_PathRewrittenByHostRoutingWithoutGrant_Returns404(
        string alias
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var hidden = await GetAsync(alias, "memberships", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task GetSchemas_AnonymousCallerWithFilter_Returns401ChallengeBeforeFilterProcessing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await Client.GetAsync(
            new Uri("Schemas?filter=userName", UriKind.Relative),
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains(response.Headers.WwwAuthenticate, item => item.Scheme == "Bearer");
        Assert.Equal("401", Text(body.RootElement, "status"));
    }

    [Fact]
    public async Task GetSchemas_AnonymousRouteWithoutAuthorizedCatalog_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await Client.GetAsync(new Uri("/public/Schemas", UriKind.Relative), cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("404", Text(body.RootElement, "status"));
    }

    [Fact]
    public async Task GetSchema_UserSchema_ListsTheStandardFallbackAmongInstantMessageTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + ScimIdentitySchemas.User.Id, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var addresses = AssertSingleNamed(body.RootElement.GetProperty("attributes"), "ims");
        var type = AssertSingleNamed(addresses.GetProperty("subAttributes"), "type");
        Assert.Contains(
            "other",
            type
                .GetProperty("canonicalValues")
                .EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Fact]
    public async Task GetSchemas_PaginationAndSortingParameters_ReturnsAllAuthorizedSchemasWithGrantedFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(
            "Schemas?count=0&sortBy=unknown&cursor=invalid&tenant=other",
            "accounts",
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(
            1,
            body
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var schema = Assert.Single(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(ScimIdentitySchemas.User.Id, Text(schema, "id"));
        var attributes = schema.GetProperty("attributes");
        Assert.DoesNotContain(attributes.EnumerateArray(), item => Text(item, "name") == "password");
        var nested = AssertSingleNamed(attributes, "name");
        Assert.DoesNotContain(
            nested
                .GetProperty("subAttributes")
                .EnumerateArray(),
            item => Text(item, "name") == "familyName");
    }

    [Theory]
    [InlineData("accounts", "urn:ietf:params:scim:schemas:core:2.0:User", "name.givenName", "Given name")]
    [InlineData("enterprise", "urn:ietf:params:scim:schemas:core:2.0:User", "password", "Credential")]
    [InlineData("memberships", "urn:ietf:params:scim:schemas:core:2.0:Group", "members.$ref", "URI")]
    [InlineData(
        "enterprise",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User",
        "manager.value",
        "identifier")]
    public async Task GetSchema_VisibleIdentityDescriptors_DescribeEveryAttributeAndSubAttribute(
        string grant,
        string schemaId,
        string knownPath,
        string expectedMeaning
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + schemaId, grant, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var descriptions = AssertDescribedAttributes(body.RootElement.GetProperty("attributes"));
        Assert.Contains(expectedMeaning, descriptions[knownPath], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetSchema_AccountsGrant_OmitsTheDescriptorsOfDeniedAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + ScimIdentitySchemas.User.Id, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var descriptions = AssertDescribedAttributes(body.RootElement.GetProperty("attributes"));
        Assert.DoesNotContain("name.familyName", descriptions.Keys);
        Assert.DoesNotContain("password", descriptions.Keys);
    }

    [Fact]
    public async Task GetSchema_GroupSchemaWithMembershipGrant_ReturnsSchemaWithTrustedLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = "Schemas/" + ScimIdentitySchemas.Group.Id + "?source=memberships";

        // Act
        using var response = await GetAsync(path, "memberships", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ScimIdentitySchemas.Group.Id, Text(body.RootElement, "id"));
        Assert.Equal("Schema", Text(body.RootElement, "meta", "resourceType"));
        Assert.StartsWith(
            "https://trusted.example/scim/v2/Schemas/",
            Text(body.RootElement, "meta", "location"),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("member-identities", new[] { "User", "Group" })]
    [InlineData("member-devices", new[] { "User", "Group", "Device", "EndpointApp" })]
    [InlineData("narrow-members", new[] { "User" })]
    public async Task GetSchema_GroupSchema_NamesOnlyTheServedMemberTypes(
        string grant,
        string[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + ScimIdentitySchemas.Group.Id, grant, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var members = AssertSingleNamed(body.RootElement.GetProperty("attributes"), "members")
            .GetProperty("subAttributes");

        Assert.Equal(expected, Names(AssertSingleNamed(members, "$ref"), "referenceTypes"));
        Assert.Equal(expected, Names(AssertSingleNamed(members, "type"), "canonicalValues"));

        static string?[] Names(
            JsonElement descriptor,
            string characteristic
        ) => descriptor
            .GetProperty(characteristic)
            .EnumerateArray()
            .Select(name => name.GetString())

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    [Theory]
    [InlineData("users-only", UserSchemaId, "groups.$ref", null)]
    [InlineData("member-identities", UserSchemaId, "groups.$ref", "Group")]
    [InlineData("devices-only", DeviceSchemaId, "groups.$ref", null)]
    [InlineData("devices-only", EndpointAppsSchemaId, "applications.$ref", null)]
    [InlineData("member-devices", EndpointAppsSchemaId, "applications.$ref", "EndpointApp")]
    [InlineData("employees", EnterpriseSchemaId, "manager.$ref", null)]
    [InlineData("users-only", EnterpriseSchemaId, "manager.$ref", "User")]
    [InlineData("users-only", UserSchemaId, "profileUrl", "external")]
    [InlineData("users-only", UserSchemaId, "meta.location", "uri")]
    public async Task GetSchema_ReferenceAttribute_NamesOnlyTheServedTargets(
        string grant,
        string schemaId,
        string path,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("Schemas/" + schemaId, grant, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var descriptor = RepresentedDescriptor(body.RootElement, path);
        Assert.Equal("reference", Text(descriptor, "type"));
        var published = descriptor.TryGetProperty("referenceTypes", out var types)
            ? Assert
                .Single(types.EnumerateArray())
                .GetString()
            : null;

        Assert.Equal(expected, published);
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("no-grant")]
    public async Task GetSchema_GroupSchemaWithoutMembershipGrant_Returns404DespiteSourceQuery(
        string grant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = "Schemas/" + ScimIdentitySchemas.Group.Id + "?source=memberships";

        // Act
        using var response = await GetAsync(path, grant, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("404", Text(body.RootElement, "status"));
    }

    [Theory]
    [InlineData("Schemas?FILTER=")]
    [InlineData("ResourceTypes?FILTER=")]
    [InlineData("ServiceProviderConfig?filter=a")]
    public async Task GetDiscovery_FilterParameter_Returns403WithoutScimType(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(path, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("403", Text(body.RootElement, "status"));
        Assert.False(body.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData("Schemas?count=0&count=5&startIndex=1&startIndex=2&sortBy=a&sortBy=b&cursor=x&cursor=y")]
    [InlineData("ResourceTypes?count=0&count=5&sortOrder=ascending&sortOrder=descending")]
    [InlineData("ServiceProviderConfig?startIndex=1&startIndex=2")]
    public async Task GetDiscovery_RepeatedIgnoredParameters_IgnoresThemWithoutADuplicateError(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(path, "accounts", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Schemas?filter=a&filter=b")]
    [InlineData("ServiceProviderConfig?filter=a&FILTER=b")]
    public async Task GetDiscovery_RepeatedFilterParameter_Returns403WithoutScimType(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(path, "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(body.RootElement.TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task GetSchema_ListedLocationOfCustomUriWithEscapedSlash_ReturnsTheCustomSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await ReadCustomSchemaLocationAsync(cancellationToken);

        // Act
        using var result = await GetAsync(location.PathAndQuery, "custom", cancellationToken);
        using var single = await BodyAsync(result, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(TestResolver.CustomId, Text(single.RootElement, "id"));
        Assert.Equal("Office", Text(single.RootElement, "name"));
        var label = Assert.Single(
            single
                .RootElement
                .GetProperty("attributes")
                .EnumerateArray());

        Assert.Equal("label", Text(label, "name"));
        Assert.Equal("string", Text(label, "type"));
        Assert.False(
            label
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.False(
            label
                .GetProperty("required")
                .GetBoolean());

        Assert.False(
            label
                .GetProperty("caseExact")
                .GetBoolean());

        Assert.Equal("readWrite", Text(label, "mutability"));
        Assert.Equal("default", Text(label, "returned"));
        Assert.Equal("none", Text(label, "uniqueness"));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task MutateSchema_CustomSchemaLocation_Returns405(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await ReadCustomSchemaLocationAsync(cancellationToken);

        // Act
        using var refused = await SendAsync(new HttpMethod(method), location.PathAndQuery, "custom", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, refused.StatusCode);
    }

    [Fact]
    public async Task GetSchema_AfterRefusedMutations_ReturnsTheUnchangedCustomSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await ReadCustomSchemaLocationAsync(cancellationToken);
        using var before = await GetAsync(location.PathAndQuery, "custom", cancellationToken);
        using var original = await BodyAsync(before, cancellationToken);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var refused = await SendAsync(method, location.PathAndQuery, "custom", cancellationToken);
        }

        // Act
        using var retained = await GetAsync(location.PathAndQuery, "custom", cancellationToken);
        using var retainedSchema = await BodyAsync(retained, cancellationToken);

        // Assert
        Assert.True(JsonElement.DeepEquals(original.RootElement, retainedSchema.RootElement));
    }

    private async Task<Uri> ReadCustomSchemaLocationAsync(
        CancellationToken cancellationToken
    )
    {
        using var list = await GetAsync("Schemas", "custom", cancellationToken);
        using var body = await BodyAsync(list, cancellationToken);
        var schema = body
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Single();

        return new Uri(Assert.IsType<string>(Text(schema, "meta", "location"), exactMatch: false));
    }

    private static Dictionary<string, string> AssertDescribedAttributes(
        JsonElement attributes
    )
    {
        var descriptions = new Dictionary<string, string>(StringComparer.Ordinal);
        Collect(attributes, string.Empty);

        return descriptions;

        void Collect(
            JsonElement descriptors,
            string prefix
        )
        {
            foreach (var descriptor in descriptors.EnumerateArray())
            {
                var path = prefix + Text(descriptor, "name");
                Assert.True(descriptor.TryGetProperty("description", out var description), path);
                var value = description.GetString();
                Assert.False(string.IsNullOrWhiteSpace(value), path);
                descriptions.Add(path, value);
                if (descriptor.TryGetProperty("subAttributes", out var children))
                {
                    Collect(children, path + ".");
                }
            }
        }
    }
}
