namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string LifecycleActor = "cache-no-store";
    private const string LifecycleUsers = "/lifecycle/Users";

    private const string MessagePrefix = "urn:ietf:params:scim:api:messages:2.0:";

    [Fact]
    public async Task PostUser_WithoutExternalId_OmitsTheExternalId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            LifecycleUsers,
            LifecycleActor,
            PartnerBody(null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);
        Assert.False(initial.RootElement.TryGetProperty("externalId", out _));
    }

    [Theory]
    [InlineData("000007")]
    [InlineData("19B5E4E6-AC74-42FA-A264-9AB8ADF9BB13")]
    [InlineData("  EXT-17  ")]
    public async Task PutUser_ExternalIdText_StoresItVerbatimUnderTheSameIdentity(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path) = await CreatePartnerAsync(cancellationToken);

        // Act
        using var replace = await SendAsync(
            HttpMethod.Put,
            path,
            LifecycleActor,
            PartnerBody(JsonSerializer.Serialize(value)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replace.StatusCode);
        using var get = await SendAsync(HttpMethod.Get, path, LifecycleActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            value,
            stored
                .RootElement
                .GetProperty("externalId")
                .GetString());

        Assert.Equal(
            id,
            stored
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("000007", "000007", 1)]
    [InlineData("000007", "7", 0)]
    [InlineData("19B5E4E6-AC74-42FA-A264-9AB8ADF9BB13", "19B5E4E6-AC74-42FA-A264-9AB8ADF9BB13", 1)]
    [InlineData("19B5E4E6-AC74-42FA-A264-9AB8ADF9BB13", "19b5e4e6-ac74-42fa-a264-9ab8adf9bb13", 0)]
    [InlineData("  EXT-17  ", "  EXT-17  ", 1)]
    [InlineData("  EXT-17  ", "EXT-17", 0)]
    public async Task SearchUsers_ExternalIdFilter_MatchesOnlyTheExactText(
        string value,
        string literal,
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path) = await CreatePartnerAsync(cancellationToken);
        using var replace = await SendAsync(
            HttpMethod.Put,
            path,
            LifecycleActor,
            PartnerBody(JsonSerializer.Serialize(value)),
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, replace.StatusCode);
        var filter = Uri.EscapeDataString("externalId eq " + JsonSerializer.Serialize(literal));

        // Act
        using var results = await SendAsync(
            HttpMethod.Get,
            LifecycleUsers + "?startIndex=1&filter=" + filter,
            LifecycleActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, results.StatusCode);
        using var page = await ReadAsync(results, cancellationToken);
        Assert.Equal(
            count,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            Enumerable.Repeat(id, count),
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(hit => hit
                    .GetProperty("id")
                    .GetString()));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("\"\"")]
    public async Task PutUser_InvalidExternalId_Returns400WithoutChange(
        string externalIdJson
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path) = await CreatePartnerAsync(cancellationToken);
        using var assigned = await SendAsync(
            HttpMethod.Put,
            path,
            LifecycleActor,
            PartnerBody("\"  EXT-17  \""),
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, assigned.StatusCode);

        // Act
        using var invalid = await SendAsync(
            HttpMethod.Put,
            path,
            LifecycleActor,
            PartnerBody(externalIdJson),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var unchanged = await SendAsync(HttpMethod.Get, path, LifecycleActor, cancellationToken);
        using var stored = await ReadAsync(unchanged, cancellationToken);
        Assert.Equal(
            "  EXT-17  ",
            stored
                .RootElement
                .GetProperty("externalId")
                .GetString());
    }

    [Fact]
    public async Task PatchUser_RemoveExternalId_KeepsTheServerIdentity()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path) = await CreatePartnerAsync(cancellationToken);
        using var assigned = await SendAsync(
            HttpMethod.Put,
            path,
            LifecycleActor,
            PartnerBody("\"  EXT-17  \""),
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, assigned.StatusCode);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"remove",
            "path":"externalId"}]}
            """;

        // Act
        using var removed = await SendAsync(HttpMethod.Patch, path, LifecycleActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        using var final = await SendAsync(HttpMethod.Get, path, LifecycleActor, cancellationToken);
        using var resource = await ReadAsync(final, cancellationToken);
        Assert.Equal(
            id,
            resource
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.False(resource.RootElement.TryGetProperty("externalId", out _));
    }

    private static string PartnerBody(
        string? externalIdJson
    ) => externalIdJson is null
        ? """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"partner"}"""
        : """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"partner","externalId":"""
        + externalIdJson
        + "}";

    private async Task<(string Id, string Path)> CreatePartnerAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            LifecycleUsers,
            LifecycleActor,
            PartnerBody(null),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            initial
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        return (id, LifecycleUsers + "/" + id);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"title":null}""")]
    [InlineData("""{"emails":[]}""")]
    [InlineData("""{"title":null,"emails":[]}""")]
    public async Task PostUser_UnassignedOptionalValues_ReturnsTheStoredRepresentationWithoutThem(
        string optional
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var data = Assert.IsType<Dictionary<string, JsonElement>>(
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(optional),
            exactMatch: false);

        data["schemas"] = JsonSerializer.SerializeToElement(new[] { ScimIdentitySchemas.User.Id });
        data["userName"] = JsonSerializer.SerializeToElement("unassigned-create");

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            LifecycleUsers,
            LifecycleActor,
            JsonSerializer.Serialize(data),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var response = await ReadAsync(created, cancellationToken);
        Assert.Equal(
            ScimIdentitySchemas.User.Id,
            Assert
                .Single(
                    response
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(response.RootElement.TryGetProperty("title", out _));
        Assert.False(response.RootElement.TryGetProperty("emails", out _));
        using var get = await SendAsync(
            HttpMethod.Get,
            LifecycleUsers
            + "/"
            + response
                .RootElement
                .GetProperty("id")
                .GetString(),
            LifecycleActor,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.True(JsonElement.DeepEquals(response.RootElement, stored.RootElement));
    }

    [Fact]
    public async Task PutUser_ClientIdentityAndMeta_KeepsServerAssignedValuesAndReplacesTheFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, path, createdAt) = await CreateReplaceableUserAsync(cancellationToken);

        // Act
        using var replaced = await ReplaceWithEngineerAsync(path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        using var state = await ReadAsync(replaced, cancellationToken);
        Assert.Equal(
            id,
            state
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            createdAt,
            state
                .RootElement
                .GetProperty("meta")
                .GetProperty("created")
                .GetString());

        Assert.Equal(
            "User",
            state
                .RootElement
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.False(state.RootElement.TryGetProperty("nickName", out _));
        Assert.Equal(
            "new@example.org",
            Assert
                .Single(
                    state
                        .RootElement
                        .GetProperty("emails")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task PutUser_WithoutRequiredUserName_Returns400WithoutChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path, _) = await CreateReplaceableUserAsync(cancellationToken);
        using var replaced = await ReplaceWithEngineerAsync(path, cancellationToken);
        using var state = await ReadAsync(replaced, cancellationToken);
        var body = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.User.Id },
                title = "invalid",
            });

        // Act
        using var invalid = await SendAsync(HttpMethod.Put, path, LifecycleActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var error = await ReadAsync(invalid, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var get = await SendAsync(HttpMethod.Get, path, LifecycleActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.True(JsonElement.DeepEquals(state.RootElement, stored.RootElement));
    }

    [Fact]
    public async Task PutUser_NullAndEmptyOptionalValues_ClearsThem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, path, _) = await CreateReplaceableUserAsync(cancellationToken);
        using var replaced = await ReplaceWithEngineerAsync(path, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, replaced.StatusCode);
        var body = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.User.Id },
                userName = "replacement",
                title = (string?)null,
                emails = Array.Empty<object>(),
            });

        // Act
        using var cleared = await SendAsync(HttpMethod.Put, path, LifecycleActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        using var reread = await SendAsync(HttpMethod.Get, path, LifecycleActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, reread.StatusCode);
        using var final = await ReadAsync(reread, cancellationToken);
        Assert.False(final.RootElement.TryGetProperty("emails", out _));
        Assert.False(final.RootElement.TryGetProperty("title", out _));
    }

    private async Task<(string Id, string Path, string? CreatedAt)> CreateReplaceableUserAsync(
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<Access>()
            .ServiceBase = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/lifecycle/");

        using var created = await SendAsync(
            HttpMethod.Post,
            LifecycleUsers,
            LifecycleActor,
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName = "initial",
                    nickName = "old",
                    emails = new[] { new { value = "old@example.org" } },
                }),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            original
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        return (id, LifecycleUsers + "/" + id, original
            .RootElement
            .GetProperty("meta")
            .GetProperty("created")
            .GetString());
    }

    private Task<HttpResponseMessage> ReplaceWithEngineerAsync(
        string path,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Put,
        path,
        LifecycleActor,
        JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.User.Id },
                id = "unrelated",
                meta = new
                {
                    created = "2001-01-01T00:00:00Z",
                    resourceType = "Group",
                },
                userName = "replacement",
                title = "engineer",
                emails = new[] { new { value = "new@example.org" } },
            }),
        cancellationToken);

    [Fact]
    public async Task GetSchemas_LifecycleMount_ListsResourceSchemasWithoutProtocolMessages()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await SendAsync(HttpMethod.Get, "/lifecycle/Schemas", LifecycleActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var catalog = await ReadAsync(list, cancellationToken);
        var ids = catalog
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(item => Assert.IsType<string>(
                item
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false))
            .ToArray();

        Assert.DoesNotContain(ids, id => id.StartsWith(MessagePrefix, StringComparison.Ordinal));
        Assert.Contains(ScimIdentitySchemas.User.Id, ids);
        Assert.Contains(ScimIdentitySchemas.Group.Id, ids);
    }

    [Theory]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:Group")]
    public async Task GetSchema_ResourceSchemaOnTheLifecycleMount_ReturnsIt(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "/lifecycle/Schemas/" + Uri.EscapeDataString(id),
            LifecycleActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var schema = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            id,
            schema
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("ListResponse")]
    [InlineData("SearchRequest")]
    [InlineData("PatchOp")]
    [InlineData("BulkRequest")]
    [InlineData("BulkResponse")]
    [InlineData("Error")]
    public async Task GetSchema_ProtocolMessageSchema_Returns404(
        string message
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var missing = await SendAsync(
            HttpMethod.Get,
            "/lifecycle/Schemas/" + Uri.EscapeDataString(MessagePrefix + message),
            LifecycleActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
