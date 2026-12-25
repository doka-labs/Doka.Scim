namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private const string WorkerUserBody = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"worker"}""";

    private static readonly string[] s_searchSchemas = ["urn:ietf:params:scim:api:messages:2.0:SearchRequest"];

    private static readonly string[] s_customEndpoints =
    [
        "/Staff:People",
        "/Staff%3aPeople",
        "/Teams/People%23external",
        "/Teams/People%3Fexternal",
        "/Teams/%7Bexternal%7D",
        "/Teams/Staff%7B",
        "/Teams/Staff%20%C3%84",
        "/Teams/People%252Fexternal",
    ];

    public static TheoryData<string> CustomEndpoints => [.. s_customEndpoints];

    public static TheoryData<string, bool> CustomEndpointVariants
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var endpoint in s_customEndpoints)
            {
                data.Add(endpoint, false);
                data.Add(endpoint, true);
            }

            return data;
        }
    }

    public static TheoryData<bool, bool, string> UnmountedWrites
    {
        get
        {
            var data = new TheoryData<bool, bool, string>();
            foreach (var versioned in new[] { false, true })
            {
                foreach (var otherVersion in new[] { false, true })
                {
                    foreach (var method in new[]
                        {
                            "GET",
                            "POST",
                            "PUT",
                            "PATCH",
                            "DELETE",
                        })
                    {
                        data.Add(versioned, otherVersion, method);
                    }
                }
            }

            return data;
        }
    }

    // WHY: Create, read, patch, search by location and delete form one lifecycle; the contract is that the location
    // returned at creation addresses the same custom user in every later step until the delete removes it.
    [Theory]
    [MemberData(nameof(CustomEndpoints))]
    public async Task CustomUserLifecycle_EndpointNeedingEscapes_KeepsTheReturnedLocationThroughout(
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartCustomEndpointHostAsync(endpoint, cancellationToken);
        var client = host.Client;
        var collection = CustomCollection(client, endpoint);
        using var createBody = new StringContent(WorkerUserBody, Encoding.UTF8, "application/scim+json");
        using var patchBody = new StringContent(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"Updated"}]}""",
            Encoding.UTF8,
            "application/scim+json");

        // Act
        using var created = await client.PostAsync(collection, createBody, cancellationToken);
        var user = await BodyAsync(created, cancellationToken);
        var location = created.Headers.Location
            ?? throw new InvalidOperationException("The created user has no location.");

        using var fetched = await client.GetAsync(location, cancellationToken);
        using var patched = await client.PatchAsync(location, patchBody, cancellationToken);
        var filter = Uri.EscapeDataString("meta.location eq " + JsonSerializer.Serialize(location.AbsoluteUri));
        using var found = await client.GetAsync(collection.AbsoluteUri + "?filter=" + filter, cancellationToken);
        using var removed = await client.DeleteAsync(location, cancellationToken);
        using var missing = await client.GetAsync(location, cancellationToken);

        // Assert
        var id = Assert
            .IsType<JsonNode>(user["id"], exactMatch: false)
            .GetValue<string>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(collection.AbsoluteUri + "/" + id, location.AbsoluteUri);
        Assert.Equal(
            location.AbsoluteUri,
            (string?)Assert
                .IsType<JsonNode>(user["meta"], exactMatch: false)["location"]);

        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        Assert.Equal(location, fetched.Content.Headers.ContentLocation);
        Assert.Equal(id, (string?)(await BodyAsync(fetched, cancellationToken))["id"]);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        var item = Assert.Single(
            Assert
                .IsType<JsonNode>((await BodyAsync(found, cancellationToken))["Resources"], exactMatch: false)
                .AsArray());

        Assert.Equal(
            id,
            (string?)Assert
                .IsType<JsonNode>(item, exactMatch: false)["id"]);

        Assert.Equal("Updated", (string?)item["displayName"]);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [MemberData(nameof(CustomEndpointVariants))]
    public async Task Get_PathOutsideTheCustomCollection_ReturnsNotFound(
        string endpoint,
        bool siblingCollection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartCustomEndpointHostAsync(endpoint, cancellationToken);
        var client = host.Client;
        var collection = CustomCollection(client, endpoint);
        var id = await CreateWorkerAsync(client, collection, cancellationToken);
        var path = siblingCollection
            ? collection.AbsoluteUri + "-other/" + id
            : Assert
                .IsType<Uri>(client.BaseAddress, exactMatch: false)
                .AbsoluteUri
                .TrimEnd('/')
            + "/Teams/elsewhere/"
            + id;

        // Act
        using var response = await client.GetAsync(new Uri(path), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(CustomEndpointVariants))]
    public async Task PostSearch_CustomCollectionByIdOrRelativeLocation_FindsTheUser(
        string endpoint,
        bool byRelativeLocation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartCustomEndpointHostAsync(endpoint, cancellationToken);
        var client = host.Client;
        var collection = CustomCollection(client, endpoint);
        var id = await CreateWorkerAsync(client, collection, cancellationToken);
        var expression = byRelativeLocation
            ? "meta.location eq " + JsonSerializer.Serialize("./" + endpoint.TrimStart('/') + "/" + id)
            : "id eq " + JsonSerializer.Serialize(id);

        using var searchBody = new StringContent(
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_searchSchemas,
                    filter = expression,
                }),
            Encoding.UTF8,
            "application/scim+json");

        // Act
        using var posted = await client.PostAsync(collection.AbsoluteUri + "/.search", searchBody, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var resources = Assert
            .IsType<JsonNode>((await BodyAsync(posted, cancellationToken))["Resources"], exactMatch: false)
            .AsArray();

        Assert.Equal(
            id,
            (string?)Assert
                .IsType<JsonNode>(Assert.Single(resources), exactMatch: false)["id"]);
    }

    [Theory]
    [InlineData("/scim", "/v3/Staff", false)]
    [InlineData("/scim", "/v3/Staff", true)]
    [InlineData("/scim/v2", "/v2/Staff", false)]
    [InlineData("/scim/v2", "/v2/Staff", true)]
    [InlineData("/scim/v2", "/v2/T%C3%A9ams", false)]
    [InlineData("/scim/v2", "/v2/T%C3%A9ams", true)]
    public async Task Search_MemberReferenceToAVersionShapedCollection_MatchesTheGroup(
        string mount,
        string endpoint,
        bool otherServiceVersion
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = new ScimSearchHttpTests();
        var (location, memberId, groupId) = await host.ArrangeVersionShapedMembershipAsync(
            mount,
            endpoint,
            cancellationToken);

        var reference = otherServiceVersion
            ? "https://scim.example/scim/v9" + endpoint + "/" + memberId
            : location.AbsoluteUri;

        // Act
        using var found = await host.SendAsync(MembersReferenceSearch(reference), "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        var result = await BodyAsync(found, cancellationToken);
        Assert.Equal(1, (int)Assert.IsType<JsonNode>(result["totalResults"], exactMatch: false));
        Assert.Equal(
            groupId,
            (string?)Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(result["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)["id"]);
    }

    [Theory]
    [InlineData("/scim", "/v3/Staff")]
    [InlineData("/scim/v2", "/v2/Staff")]
    [InlineData("/scim/v2", "/v2/T%C3%A9ams")]
    public async Task Search_MemberReferenceRelativeToAnotherCollection_MatchesNoGroup(
        string mount,
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = new ScimSearchHttpTests();
        var (_, memberId, _) = await host.ArrangeVersionShapedMembershipAsync(mount, endpoint, cancellationToken);

        // Act
        using var found = await host.SendAsync(MembersReferenceSearch("Staff/" + memberId), "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal(
            0,
            (int)Assert.IsType<JsonNode>(
                (await BodyAsync(found, cancellationToken))["totalResults"],
                exactMatch: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_ConfiguredVersionSegment_ReturnsTheLocationUnderTheMount(
        bool versioned
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await StartMountedHostAsync(versioned, cancellationToken);
        var host = owned ?? this;

        // Act
        using var created = await host.SendAsync("Users", "alice", MountedUser(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var initial = await BodyAsync(created, cancellationToken);
        var location = MountedLocation(
            versioned,
            Assert
                .IsType<JsonNode>(initial["id"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(location, created.Headers.Location?.AbsoluteUri);
        Assert.Equal(
            location,
            (string?)Assert
                .IsType<JsonNode>(initial["meta"], exactMatch: false)["location"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Get_ConfiguredVersionSegmentWithRepeatedUnknownParameters_ReturnsTheStoredUser(
        bool versioned
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await StartMountedHostAsync(versioned, cancellationToken);
        var host = owned ?? this;
        using var created = await host.SendAsync("Users", "alice", MountedUser(), cancellationToken);
        var initial = await BodyAsync(created, cancellationToken);
        var id = Assert
            .IsType<JsonNode>(initial["id"], exactMatch: false)
            .GetValue<string>();

        var location = MountedLocation(versioned, id);

        // Act
        using var fetched = await host.SendAsync(
            "Users/" + id + "?unrecognized=one&unrecognized=two",
            "alice",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        var user = await BodyAsync(fetched, cancellationToken);
        Assert.Equal(id, (string?)user["id"]);
        Assert.Equal("mounted", (string?)user["userName"]);
        Assert.Equal(location, fetched.Content.Headers.ContentLocation?.AbsoluteUri);
        Assert.Equal(
            location,
            (string?)Assert
                .IsType<JsonNode>(user["meta"], exactMatch: false)["location"]);

        Assert.Equal(
            (string?)Assert
                .IsType<JsonNode>(initial["meta"], exactMatch: false)["created"],
            (string?)Assert
                .IsType<JsonNode>(user["meta"], exactMatch: false)["created"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task List_ConfiguredVersionSegmentWithAnUnknownParameter_ReturnsTheReadRepresentation(
        bool versioned
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await StartMountedHostAsync(versioned, cancellationToken);
        var host = owned ?? this;
        var user = await host.CreateAndReadMountedUserAsync(cancellationToken);

        // Act
        using var search = await host.SendAsync("Users?startIndex=1&unknown=drop", "alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        var listed = await BodyAsync(search, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:ListResponse",
            (string?)Assert.Single(
                Assert
                    .IsType<JsonNode>(listed["schemas"], exactMatch: false)
                    .AsArray()));

        Assert.True(
            JsonNode.DeepEquals(
                user,
                Assert.Single(
                    Assert
                        .IsType<JsonNode>(listed["Resources"], exactMatch: false)
                        .AsArray())));
    }

    [Theory]
    [InlineData(false, ".search")]
    [InlineData(false, "Users/.search")]
    [InlineData(true, ".search")]
    [InlineData(true, "Users/.search")]
    public async Task PostSearch_ConfiguredVersionSegment_ReturnsTheReadRepresentationAsAListResponse(
        bool versioned,
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await StartMountedHostAsync(versioned, cancellationToken);
        var host = owned ?? this;
        var user = await host.CreateAndReadMountedUserAsync(cancellationToken);
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:SearchRequest"),
            ["filter"] = "userName eq \"mounted\"",
            ["startIndex"] = 1,
        };

        // Act
        using var posted = await host.SendAsync(endpoint, "alice", search, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        Assert.Equal("application/scim+json", posted.Content.Headers.ContentType?.ToString());
        var matches = await BodyAsync(posted, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:ListResponse",
            (string?)Assert.Single(
                Assert
                    .IsType<JsonNode>(matches["schemas"], exactMatch: false)
                    .AsArray()));

        Assert.True(
            JsonNode.DeepEquals(
                user,
                Assert.Single(
                    Assert
                        .IsType<JsonNode>(matches["Resources"], exactMatch: false)
                        .AsArray())));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task List_ConfiguredVersionSegmentWithAnInvalidCount_ReturnsAScimError(
        bool versioned
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await StartMountedHostAsync(versioned, cancellationToken);
        var host = owned ?? this;
        await host.CreateAndReadMountedUserAsync(cancellationToken);

        // Act
        using var invalid = await host.SendAsync("Users?count=broken&unknown=drop", "alice", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/scim+json", invalid.Content.Headers.ContentType?.ToString());
        var error = await BodyAsync(invalid, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            (string?)Assert.Single(
                Assert
                    .IsType<JsonNode>(error["schemas"], exactMatch: false)
                    .AsArray()));

        Assert.Equal("400", (string?)error["status"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)error["detail"]));
    }

    [Theory]
    [MemberData(nameof(UnmountedWrites))]
    public async Task Request_UnmountedVersionPath_ReturnsNotFoundAndLeavesTheStoredUser(
        bool versioned,
        bool otherVersion,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await StartMountedHostAsync(versioned, cancellationToken);
        var host = owned ?? this;
        var user = await host.CreateAndReadMountedUserAsync(cancellationToken);
        using var request = UnmountedRequest(
            new HttpMethod(method),
            UnmountedCollection(versioned, otherVersion),
            Assert
                .IsType<JsonNode>(user["id"], exactMatch: false)
                .GetValue<string>());

        // Act
        using var missing = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Null(missing.Headers.Location);
        using var confirmed = await host.SendAsync("Users?startIndex=1", "alice", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var resources = Assert
            .IsType<JsonNode>((await BodyAsync(confirmed, cancellationToken))["Resources"], exactMatch: false)
            .AsArray();

        Assert.True(JsonNode.DeepEquals(user, Assert.Single(resources)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task List_UnmountedVersionCollection_ReturnsNotFound(
        bool versioned,
        bool otherVersion
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await StartMountedHostAsync(versioned, cancellationToken);
        var host = owned ?? this;
        await host.CreateAndReadMountedUserAsync(cancellationToken);

        // Act
        using var missingCollection = await host.SendAsync(
            UnmountedCollection(versioned, otherVersion),
            "alice",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missingCollection.StatusCode);
    }

    [Theory]
    [InlineData("GET", "Users/{0}")]
    [InlineData("GET", "Users?startIndex=1")]
    [InlineData("DELETE", "Users/{0}")]
    public async Task Request_InventoryRebindToAnotherBasePath_WithholdsTheUserAndKeepsItStored(
        string method,
        string pathFormat
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("original", cancellationToken);
        var id = await SingleUserIdAsync(cancellationToken);
        await using var changed = new ScimSearchHttpTests();
        await changed.StartAsync(new SearchHostOptions { BasePath = "/scim/v2" }, cancellationToken);
        await Database.CopyToAsync(changed.Database, cancellationToken);
        var path = string.Format(CultureInfo.InvariantCulture, pathFormat, id);

        // Act
        using var response = await changed.SendAsync(path, "alice", null, new HttpMethod(method), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await BodyAsync(response, cancellationToken);
        Assert.Equal("503", (string?)error["status"]);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.False(error.ContainsKey("Resources"));
        Assert.False(error.ContainsKey("userName"));
        await changed.AssertOneUserAndJournalEntryAsync(cancellationToken);
    }

    [Theory]
    [InlineData("GET", "Directory/People/{0}")]
    [InlineData("GET", "Directory/People?count=0")]
    [InlineData("DELETE", "Directory/People/{0}")]
    public async Task Request_ResourceTypeRemountedToAnotherEndpoint_WithholdsTheUserAndKeepsItStored(
        string method,
        string pathFormat
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("original", cancellationToken);
        var id = await SingleUserIdAsync(cancellationToken);
        var moved = new ScimResourceTypeDefinition("User", "/Directory/People", ScimIdentitySchemas.User);
        await using var changed = new ScimSearchHttpTests();
        await changed.StartAsync(new SearchHostOptions { ResourceTypes = [moved] }, cancellationToken);
        await Database.CopyToAsync(changed.Database, cancellationToken);
        var path = string.Format(CultureInfo.InvariantCulture, pathFormat, id);

        // Act
        using var refused = await changed.SendAsync(path, "alice", null, new HttpMethod(method), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        var error = await BodyAsync(refused, cancellationToken);
        Assert.Equal("503", (string?)error["status"]);
        Assert.False(error.ContainsKey("userName"));
        Assert.False(error.ContainsKey("totalResults"));
        Assert.Null(refused.Content.Headers.ContentLocation);
        await changed.AssertOneUserAndJournalEntryAsync(cancellationToken);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(1)]
    public async Task ServiceProviderConfig_ConfiguredMaximumPageSize_PublishesItAsBothMaximums(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeMaximumPageSizeAsync(maximum, cancellationToken);

        // Act
        using var config = await SendAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        var document = await BodyAsync(config, cancellationToken);
        Assert.Equal(
            maximum,
            (int)Assert.IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(document["filter"], exactMatch: false)["maxResults"],
                exactMatch: false));

        Assert.Equal(
            maximum,
            (int)Assert.IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(document["pagination"], exactMatch: false)["maxPageSize"],
                exactMatch: false));
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(1)]
    public async Task CursorSearch_CountAboveTheConfiguredMaximum_ReturnsInvalidCount(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeMaximumPageSizeAsync(maximum, cancellationToken);

        // Act
        using var cursor = await SendAsync($"Users?cursor=&count={maximum + 1}", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, cursor.StatusCode);
        Assert.Equal("invalidCount", (string?)(await BodyAsync(cursor, cancellationToken))["scimType"]);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(1)]
    public async Task OffsetSearch_CountAboveTheConfiguredMaximum_ReturnsAPageOfAtMostTheMaximum(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ArrangeMaximumPageSizeAsync(maximum, cancellationToken);

        // Act
        using var offset = await SendAsync($"Users?startIndex=1&count={maximum + 1}", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, offset.StatusCode);
        var page = await BodyAsync(offset, cancellationToken);
        Assert.Equal(2, (int)Assert.IsType<JsonNode>(page["totalResults"], exactMatch: false));
        Assert.Equal(
            Math.Min(2, maximum),
            Assert
                .IsType<JsonNode>(page["Resources"], exactMatch: false)
                .AsArray()
                .Count);
    }

    [Theory]
    [InlineData("ServiceProviderConfig")]
    [InlineData("Schemas")]
    [InlineData("ResourceTypes")]
    public async Task Discovery_PagingAndSortingParameters_AreIgnored(
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var baseline = await SendAsync(endpoint, "cap-time", cancellationToken);
        var expected = await BodyAsync(baseline, cancellationToken);

        // Act
        using var ignored = await SendAsync(
            endpoint + "?sortBy=id&sortOrder=descending&startIndex=1000&count=0&cursor=unused",
            "cap-time",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ignored.StatusCode);
        Assert.True(JsonNode.DeepEquals(expected, await BodyAsync(ignored, cancellationToken)));
    }

    [Theory]
    [InlineData("ServiceProviderConfig", "filter")]
    [InlineData("ServiceProviderConfig", "FILTER")]
    [InlineData("ServiceProviderConfig", "Filter")]
    [InlineData("Schemas", "filter")]
    [InlineData("Schemas", "FILTER")]
    [InlineData("Schemas", "Filter")]
    [InlineData("ResourceTypes", "filter")]
    [InlineData("ResourceTypes", "FILTER")]
    [InlineData("ResourceTypes", "Filter")]
    public async Task Discovery_FilterParameterInAnyCase_IsForbidden(
        string endpoint,
        string parameter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var forbidden = await SendAsync(endpoint + "?count=0&" + parameter + "=", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var error = await BodyAsync(forbidden, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            (string?)Assert.Single(
                Assert
                    .IsType<JsonNode>(error["schemas"], exactMatch: false)
                    .AsArray()));

        Assert.Equal("403", (string?)error["status"]);
        Assert.False(error.ContainsKey("scimType"));
    }

    private static async Task<ScimSearchHttpTests> StartCustomEndpointHostAsync(
        string endpoint,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        var type = new ScimResourceTypeDefinition("User", endpoint, ScimIdentitySchemas.User);
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes = [type],
                BasePath = "/scim/v2",
            },
            cancellationToken);

        var client = host.Client;
        host.App.Services.GetRequiredService<FixturePolicies>()
            .ServiceBase = Assert.IsType<Uri>(client.BaseAddress, exactMatch: false);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "alice");

        return host;
    }

    private static Uri CustomCollection(
        HttpClient client,
        string endpoint
    ) => new(
        Assert
            .IsType<Uri>(client.BaseAddress, exactMatch: false)
            .AbsoluteUri
            .TrimEnd('/')
        + endpoint);

    private static async Task<string> CreateWorkerAsync(
        HttpClient client,
        Uri collection,
        CancellationToken cancellationToken
    )
    {
        using var createBody = new StringContent(WorkerUserBody, Encoding.UTF8, "application/scim+json");
        using var created = await client.PostAsync(collection, createBody, cancellationToken);
        RequireStatus(created, HttpStatusCode.Created);

        return Assert
            .IsType<JsonNode>((await BodyAsync(created, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();
    }

    private async Task<(Uri Location, string MemberId, string GroupId)> ArrangeVersionShapedMembershipAsync(
        string mount,
        string endpoint,
        CancellationToken cancellationToken
    )
    {
        var user = new ScimResourceTypeDefinition("User", endpoint, ScimIdentitySchemas.User);
        var employee = new ScimResourceTypeDefinition("Employee", "/Staff", ScimIdentitySchemas.User);
        await StartAsync(
            new SearchHostOptions
            {
                ResourceTypes = [user, employee, ScimIdentityResourceTypes.Group],
                BasePath = mount,
            },
            cancellationToken);

        using var created = await SendAsync(
            endpoint.TrimStart('/'),
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = "worker",
            },
            cancellationToken);

        RequireStatus(created, HttpStatusCode.Created);
        var location = created.Headers.Location
            ?? throw new InvalidOperationException("The created user has no location.");

        using var group = await SendAsync(
            "Groups",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
                ["displayName"] = "team",
                ["members"] = new JsonArray(new JsonObject { ["$ref"] = location.AbsoluteUri }),
            },
            cancellationToken);

        RequireStatus(group, HttpStatusCode.Created);
        var groupId = Assert
            .IsType<JsonNode>((await BodyAsync(group, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();

        var memberId = Assert
            .IsType<JsonNode>((await BodyAsync(created, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();

        return (location, memberId, groupId);
    }

    private static string MembersReferenceSearch(
        string reference
    ) => "Groups?startIndex=1&filter=" + Uri.EscapeDataString("members.$ref eq " + JsonSerializer.Serialize(reference));

    private static async Task<ScimSearchHttpTests?> StartMountedHostAsync(
        bool versioned,
        CancellationToken cancellationToken
    )
    {
        if (!versioned)
        {
            return null;
        }

        var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { BasePath = "/scim/v2" }, cancellationToken);

        return host;
    }

    private static JsonObject MountedUser() => new()
    {
        ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
        ["userName"] = "mounted",
    };

    private static string MountedLocation(
        bool versioned,
        string id
    ) => "https://scim.example"
        + (versioned
            ? "/scim/v2"
            : "/scim")
        + "/Users/"
        + id;

    private async Task<JsonObject> CreateAndReadMountedUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync("Users", "alice", MountedUser(), cancellationToken);
        RequireStatus(created, HttpStatusCode.Created);
        var id = Assert
            .IsType<JsonNode>((await BodyAsync(created, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();

        using var fetched = await SendAsync("Users/" + id, "alice", cancellationToken);
        RequireStatus(fetched, HttpStatusCode.OK);

        return await BodyAsync(fetched, cancellationToken);
    }

    private static string UnmountedCollection(
        bool versioned,
        bool otherVersion
    ) => otherVersion
        ? "/scim/v1/Users"
        : versioned
            ? "/scim/Users"
            : "/scim/v2/Users";

    private static HttpRequestMessage UnmountedRequest(
        HttpMethod method,
        string collection,
        string id
    )
    {
        var request = new HttpRequestMessage(
            method,
            method == HttpMethod.Post
                ? collection
                : collection + "/" + id);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "alice");
        if (method == HttpMethod.Post
            || method == HttpMethod.Put)
        {
            request.Content = new StringContent(
                """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"other"}""",
                Encoding.UTF8,
                "application/scim+json");
        }
        else if (method == HttpMethod.Patch)
        {
            request.Content = new StringContent(
                """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + """{"op":"replace","path":"userName","value":"other"}]}""",
                Encoding.UTF8,
                "application/scim+json");
        }

        return request;
    }

    private async Task<string> SingleUserIdAsync(
        CancellationToken cancellationToken
    )
    {
        using var list = await SendAsync("Users", "alice", cancellationToken);

        var user = (await BodyAsync(list, cancellationToken))["Resources"]
            ?.AsArray()
            .Single();

        return (string?)user?["id"] ?? throw new InvalidOperationException("The listed user has no id.");
    }

    private async Task AssertOneUserAndJournalEntryAsync(
        CancellationToken cancellationToken
    )
    {
        await using var check = App.Services.CreateAsyncScope();
        var context = check.ServiceProvider.GetRequiredService<HostContext>();
        Assert.Equal(
            1,
            await context
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await context
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private async Task ArrangeMaximumPageSizeAsync(
        int maximum,
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<FixturePolicies>()
            .MaximumPageSize = maximum;

        await CreateAsync("first", cancellationToken);
        await CreateAsync("second", cancellationToken);
    }
}
