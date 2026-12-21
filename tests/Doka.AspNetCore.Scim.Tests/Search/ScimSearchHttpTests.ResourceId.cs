using System.Collections.Immutable;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on single reads whose store supplies malformed, ambiguous or foreign identities and extensions.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task Read_MalformedVisiblePrimitiveList_Returns503WithoutTagOrTheMalformedValue(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(LabelListType(), MalformedLabels(), cancellationToken);

        // Act
        using var response = await host.SendAsync(
            "Users/ACCOUNT",
            "all",
            null,
            new HttpMethod(method),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain("restricted-marker", await response.Content.ReadAsStringAsync(cancellationToken));
    }

    [Fact]
    public async Task Get_MalformedListInASchemaTheCallerCannotRead_ReturnsTheResourceWithoutTheSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(LabelListType(), MalformedLabels(), cancellationToken);

        // Act
        var reply = await host.ReplyAsync("Users/ACCOUNT", "nested-schema-denied", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.False(reply.Body.ContainsKey(BadgeSchema));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "{\"badge\":\"restricted-marker\"}")]
    [InlineData(1, "[]")]
    [InlineData(2, null)]
    public async Task Get_RequiredExtensionHiddenFromTheCaller_Returns503(
        int declarations,
        string? body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(
            BadgeType(true, "badge"),
            BadgeDocument(declarations, body, false),
            cancellationToken);

        // Act
        var reply = await host.ReplyAsync("Users/ACCOUNT", "nested-schema-denied", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.False(reply.Body.ContainsKey("userName"));
    }

    [Fact]
    public async Task Get_UnrestrictedReadOfAWellFormedRequiredExtension_ReturnsOk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(
            BadgeType(true, "badge"),
            BadgeDocument(1, "{\"badge\":\"restricted-marker\"}", false),
            cancellationToken);

        // Act
        var reply = await host.ReplyAsync("Users/ACCOUNT", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "[]")]
    [InlineData(2, null)]
    public async Task Get_UnrestrictedReadOfAMissingMalformedOrRepeatedRequiredExtension_Returns503(
        int declarations,
        string? body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(
            BadgeType(true, "badge"),
            BadgeDocument(declarations, body, false),
            cancellationToken);

        // Act
        var reply = await host.ReplyAsync("Users/ACCOUNT", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [InlineData(true, true, null, false)]
    [InlineData(false, false, null, false)]
    public async Task Get_ConsistentExtensionDeclaration_ListsTheExtensionOnlyWhenDeclared(
        bool required,
        bool declared,
        string? extensionJson,
        bool useAlias
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(
            BadgeType(required, "label"),
            BadgeDocument(
                declared
                    ? 1
                    : 0,
                extensionJson,
                useAlias),
            cancellationToken);

        // Act
        var reply = await host.ReplyAsync("Users/ACCOUNT?attributes=userName", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(
            declared,
            (reply
                    .Body["schemas"]
                    ?.AsArray()
                ?? []).Any(id => (string?)id == BadgeSchema));
    }

    [Theory]
    [InlineData(true, false, null, false)]
    [InlineData(false, false, "{}", false)]
    [InlineData(false, true, "[]", false)]
    [InlineData(false, false, "{}", true)]
    [InlineData(true, true, "{}", true)]
    public async Task Get_InconsistentExtensionDeclaration_Returns503WithoutTag(
        bool required,
        bool declared,
        string? extensionJson,
        bool useAlias
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(
            BadgeType(required, "label"),
            BadgeDocument(
                declared
                    ? 1
                    : 0,
                extensionJson,
                useAlias),
            cancellationToken);

        // Act
        using var response = await host.SendAsync("Users/ACCOUNT?attributes=userName", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.ETag);
    }

    [Theory]
    [InlineData("""{"id":"ACCOUNT","ID":"other"}""")]
    [InlineData("""{"id":"ACCOUNT","META":{"RESOURCETYPE":"Group"}}""")]
    [InlineData("""{"id":"ACCOUNT","meta":{"resourceType":"User","RESOURCETYPE":"User"}}""")]
    [InlineData("""{"id":"ACCOUNT","meta":{},"META":{}}""")]
    public async Task Get_SuppliedResourceWithAnAmbiguousOrForeignIdentity_Returns503WithoutTagOrValues(
        string attributes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(
            null,
            IdentityDocument(attributes, "schemas"),
            cancellationToken);

        // Act
        using var response = await host.SendAsync("Users/ACCOUNT", "alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain(
            "private-value",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_SuppliedResourceWithCaseVariantIdentityMembers_ProjectsTheBoundIdentity()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(null, CaseVariantIdentity(), cancellationToken);

        // Act
        var reply = await host.ReplyAsync("Users/ACCOUNT", "alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("ACCOUNT", (string?)reply.Body["id"]);
        Assert.Equal(
            "User",
            (string?)reply
                .Body["meta"]?["resourceType"]);

        Assert.Equal(
            "2026-01-02T03:04:05Z",
            (string?)reply
                .Body["meta"]?["created"]);

        Assert.EndsWith(
            "/Users/ACCOUNT",
            (string?)reply
                .Body["meta"]?["location"],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostUser_StoreSupplyingCaseVariantIdentityMembers_ReturnsTheBoundLocationAndId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithSuppliedAsync(null, CaseVariantIdentity(), cancellationToken);
        var document = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
            ["userName"] = "member",
        };

        // Act
        using var created = await host.SendAsync("Users", "alice", document, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.EndsWith("/Users/ACCOUNT", created.Headers.Location?.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal("ACCOUNT", (string?)(await BodyAsync(created, cancellationToken))["id"]);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task Read_StoreReturningAnotherResource_Returns503WithoutHeadersOrValues(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithStoreAsync(new MismatchedIdentityStore(), cancellationToken);

        // Act
        using var response = await host.SendAsync(
            "Users/account",
            "alice",
            null,
            new HttpMethod(method),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.DoesNotContain(
            "private-value",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task Read_ConditionalReadOfAnotherResource_Returns503WithoutTag(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithStoreAsync(new MismatchedIdentityStore(), cancellationToken);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri("Users/account", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "alice");
        request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);

        // Act
        using var conditional = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, conditional.StatusCode);
        Assert.Null(conditional.Headers.ETag);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task Read_ExactIdentityOfTheStoredResource_ReturnsOk(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithStoreAsync(new MismatchedIdentityStore(), cancellationToken);

        // Act
        using var exact = await host.SendAsync(
            "Users/ACCOUNT",
            "alice",
            null,
            new HttpMethod(method),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("GET", true)]
    public async Task Read_FieldsRevokedAfterTheStoreRead_Returns503WithoutHeadersOrValues(
        string method,
        bool conditional
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new MismatchedIdentityStore();
        await using var host = await StartWithStoreAsync(store, cancellationToken);
        using var request = await host.ArrangeRevocationAfterReadAsync(store, method, conditional, cancellationToken);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.DoesNotContain(
            "private-value",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("GET", true)]
    public async Task Get_RetryAfterTheFieldRevocation_ReturnsTheRestrictedRepresentationWithANewTag(
        string method,
        bool conditional
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new MismatchedIdentityStore();
        await using var host = await StartWithStoreAsync(store, cancellationToken);
        var baselineTag = await host.ReadTagAsync(cancellationToken);
        using (var request = await host.ArrangeRevocationAfterReadAsync(store, method, conditional, cancellationToken))
        {
            using var withheld = await host.Client.SendAsync(request, cancellationToken);
        }

        // Act
        using var retry = await host.SendAsync("Users/ACCOUNT", "snapshot", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Null((await BodyAsync(retry, cancellationToken))["userName"]);
        Assert.NotEqual(baselineTag, retry.Headers.ETag);
    }

    [Fact]
    public async Task Delete_StoreReturningAnotherResourceToTheGuard_Returns503WithoutDeleting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new MismatchedIdentityStore();
        await using var host = await StartWithStoreAsync(store, cancellationToken);

        // Act
        using var response = await host.SendAsync("Users/account", "alice", null, HttpMethod.Delete, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(store.Deleted);
    }

    private static ScimResourceTypeDefinition LabelListType()
    {
        var user = ScimIdentityResourceTypes.User;
        var extension = new ScimSchemaDefinition(
            BadgeSchema,
            "Badge",
            [new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true)]);

        return new ScimResourceTypeDefinition(
            user.Name,
            user.Endpoint,
            user.BaseSchema,
            [new ScimSchemaExtension(extension, false)]);
    }

    /// <summary>Builds a user whose visible label list holds an object with a restricted marker.</summary>
    private static JsonObject MalformedLabels() => new()
    {
        ["id"] = "ACCOUNT",
        ["schemas"] = new JsonArray(ScimIdentityResourceTypes.User.BaseSchema.Id, BadgeSchema),
        ["userName"] = "member",
        [BadgeSchema] = new JsonObject
        {
            ["labels"] = new JsonArray("valid", new JsonObject { ["private"] = "restricted-marker" }),
        },
    };

    private static ScimResourceTypeDefinition BadgeType(
        bool required,
        string attribute
    )
    {
        var user = ScimIdentityResourceTypes.User;
        var extension = new ScimSchemaDefinition(
            BadgeSchema,
            "Badge",
            [new ScimAttributeDefinition(attribute, ScimAttributeType.Text)]);

        return new ScimResourceTypeDefinition(
            user.Name,
            user.Endpoint,
            user.BaseSchema,
            [new ScimSchemaExtension(extension, required)]);
    }

    /// <summary>
    /// Builds a user that declares the badge schema the given number of times and holds the extension body, under
    /// the schema id or under its upper-case alias.
    /// </summary>
    private static JsonObject BadgeDocument(
        int declarations,
        string? body,
        bool useAlias
    )
    {
        var schemas = new JsonArray(ScimIdentityResourceTypes.User.BaseSchema.Id);
        for (var index = 0; index < declarations; index++)
        {
            schemas.Add(BadgeSchema);
        }

        var document = new JsonObject
        {
            ["id"] = "ACCOUNT",
            ["schemas"] = schemas,
            ["userName"] = "member",
        };

        if (body is not null)
        {
            document[useAlias
                ? BadgeSchema.ToUpperInvariant()
                : BadgeSchema] = JsonNode.Parse(body);
        }

        return document;
    }

    private static JsonObject IdentityDocument(
        string attributes,
        string schemasMember
    )
    {
        var document = JsonNode
                .Parse(attributes)
                ?.AsObject()
            ?? throw new InvalidOperationException("The identity attributes are empty.");

        document[schemasMember] = new JsonArray(ScimIdentitySchemas.User.Id);
        document["userName"] = "private-value";

        return document;
    }

    /// <summary>Builds a user whose identity members are spelled in other cases than the projection uses.</summary>
    private static JsonObject CaseVariantIdentity() => IdentityDocument(
        """{"ID":"ACCOUNT","Meta":"""
        + """{"ResourceType":"User","Created":"2026-01-02T03:04:05Z","Location":"https://stale.invalid/"}}""",
        "SCHEMAS");

    private static Task<ScimSearchHttpTests> StartWithSuppliedAsync(
        ScimResourceTypeDefinition? type,
        JsonObject document,
        CancellationToken cancellationToken
    ) => StartWithStoreAsync(
        new MismatchedIdentityStore { Supplied = JsonSerializer.SerializeToElement(document) },
        cancellationToken,
        type);

    private static async Task<ScimSearchHttpTests> StartWithStoreAsync(
        MismatchedIdentityStore store,
        CancellationToken cancellationToken,
        ScimResourceTypeDefinition? type = null
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceService = store,
                ResourceTypes = type is null
                    ? null
                    : [type],
            },
            cancellationToken);

        return host;
    }

    private async Task<EntityTagHeaderValue> ReadTagAsync(
        CancellationToken cancellationToken
    )
    {
        using var baseline = await SendAsync("Users/ACCOUNT", "snapshot", cancellationToken);
        baseline.EnsureSuccessStatusCode();

        return baseline.Headers.ETag ?? throw new InvalidOperationException("The baseline read sends no tag.");
    }

    /// <summary>
    /// Reads the resource once, lets the field policy change after the next store read and returns the request that
    /// reads it, conditional on the baseline tag when asked.
    /// </summary>
    private async Task<HttpRequestMessage> ArrangeRevocationAfterReadAsync(
        MismatchedIdentityStore store,
        string method,
        bool conditional,
        CancellationToken cancellationToken
    )
    {
        var tag = await ReadTagAsync(cancellationToken);
        var policies = App.Services.GetRequiredService<FixturePolicies>();
        store.AfterRead = () => policies.Revision = "restricted-fields";
        var request = new HttpRequestMessage(new HttpMethod(method), new Uri("Users/ACCOUNT", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "snapshot");
        if (conditional)
        {
            request.Headers.IfNoneMatch.Add(tag);
        }

        return request;
    }

    private sealed class MismatchedIdentityStore : IScimResourceService
    {
        internal Action? AfterRead { get; set; }
        internal bool Deleted { get; private set; }

        internal JsonElement? Supplied { get; init; }

        public Task<ScimResourceSnapshot?> GetAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            CancellationToken cancellationToken
        )
        {
            AfterRead?.Invoke();
            return Task.FromResult<ScimResourceSnapshot?>(Snapshot(type));
        }

        public Task<ScimResourceSnapshot> CreateAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceInput input,
            CancellationToken cancellationToken
        ) => Supplied.HasValue
            ? Task.FromResult(Snapshot(type))
            : throw new NotSupportedException();

        public Task<ScimResourceSnapshot> ReplaceAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            ScimResourceInput input,
            ScimWriteGuard? guard,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<ScimResourceSnapshot> PatchAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            ImmutableArray<ScimPatchOperation> operations,
            ScimWriteGuard? guard,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task DeleteAsync(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string id,
            ScimWriteGuard? guard,
            CancellationToken cancellationToken
        )
        {
            guard?.Invoke(Snapshot(type));
            Deleted = true;

            return Task.CompletedTask;
        }

        private ScimResourceSnapshot Snapshot(
            ScimResourceTypeDefinition type
        ) => new(
            Supplied
            ?? JsonSerializer.SerializeToElement(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    id = "ACCOUNT",
                    userName = "private-value",
                }),
            1);
    }
}
