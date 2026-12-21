namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string ThresholdActor = "cache-no-store";

    private const string OneIdentityBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
         {"method":"POST","path":"/Users","bulkId":"local",
         "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}},
         {"method":"PUT","path":"/Users/bulkId:local","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
         "userName":"replaced"}},
         {"method":"PATCH","path":"/Users/bulkId:local",
         "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
          "Operations":[{"op":"add","path":"externalId","value":"reference"}]}},
         {"method":"DELETE","path":"/Users/bulkId:local"}]}
        """;

    private static readonly string[] s_thresholdNames = ["first", "first", "second", "second", "third"];

    [Theory]
    [InlineData(1, "201 409 424 424 424")]
    [InlineData(2, "201 409 201 409 424")]
    [InlineData(null, "201 409 201 409 201")]
    public async Task PostBulk_FailOnErrorsThreshold_ReportsEveryOperationInOrderUntilTheThreshold(
        int? threshold,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await PostThresholdBulkAsync(threshold, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var receipt = await ReadAsync(response, cancellationToken);
        var results = receipt
            .RootElement
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            s_thresholdNames.Select((_, index) => "row-" + index),
            results.Select(part => part
                .GetProperty("bulkId")
                .GetString()));

        Assert.Equal(
            expected.Split(' '),
            results.Select(part => part
                .GetProperty("status")
                .GetString()));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public async Task PostBulk_FailOnErrorsThreshold_ReturnsEachCreatedUserAsStoredAtItsLocation(
        int? threshold
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await PostThresholdBulkAsync(threshold, cancellationToken);

        // Assert
        using var receipt = await ReadAsync(response, cancellationToken);
        var created = receipt
            .RootElement
            .GetProperty("Operations")
            .EnumerateArray()
            .Select((part, index) => (Part: part, Name: s_thresholdNames[index]))
            .Where(item => item
                .Part
                .GetProperty("status")
                .ValueEquals("201"))
            .ToArray();

        Assert.NotEmpty(created);
        foreach (var (part, name) in created)
        {
            var body = part.GetProperty("response");
            Assert.Equal(
                name,
                body
                    .GetProperty("userName")
                    .GetString());

            using var verify = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(
                    Assert.IsType<string>(
                        part
                            .GetProperty("location")
                            .GetString(),
                        exactMatch: false)));

            verify.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ThresholdActor);
            verify.Headers.Accept.ParseAdd("application/scim+json");
            using var get = await Client.SendAsync(verify, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            using var saved = await ReadAsync(get, cancellationToken);
            Assert.True(JsonElement.DeepEquals(body, saved.RootElement));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public async Task PostBulk_FailOnErrorsThreshold_ReportsEveryFailureWithoutLocation(
        int? threshold
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await PostThresholdBulkAsync(threshold, cancellationToken);

        // Assert
        using var receipt = await ReadAsync(response, cancellationToken);
        var failures = receipt
            .RootElement
            .GetProperty("Operations")
            .EnumerateArray()
            .Where(part => !part
                .GetProperty("status")
                .ValueEquals("201"))
            .ToArray();

        Assert.NotEmpty(failures);
        Assert.All(failures, part => Assert.False(part.TryGetProperty("location", out _)));
        Assert.All(
            failures,
            part => Assert.Equal(
                part
                    .GetProperty("status")
                    .GetString(),
                part
                    .GetProperty("response")
                    .GetProperty("status")
                    .GetString()));

        Assert.All(
            failures.Where(part => part
                .GetProperty("status")
                .ValueEquals("409")),
            part => Assert.Equal(
                "uniqueness",
                part
                    .GetProperty("response")
                    .GetProperty("scimType")
                    .GetString()));
    }

    [Theory]
    [InlineData(1, "first")]
    [InlineData(2, "first second")]
    [InlineData(null, "first second third")]
    public async Task PostBulk_FailOnErrorsThreshold_CommitsAndJournalsOnlyTheCreatedUsers(
        int? threshold,
        string created
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var expectedNames = created.Split(' ');

        // Act
        using var response = await PostThresholdBulkAsync(threshold, cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        Assert.Equal(
            expectedNames,
            await db
                .Set<ScimUser>()
                .OrderBy(user => user.UserName)
                .Select(user => user.UserName)
                .ToArrayAsync(cancellationToken));

        Assert.Equal(
            expectedNames.Length,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private Task<HttpResponseMessage> PostThresholdBulkAsync(
        int? threshold,
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<Access>()
            .ServiceBase = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/lifecycle/");

        var request = new Dictionary<string, object>
        {
            ["schemas"] = new[] { "urn:ietf:params:scim:api:messages:2.0:BulkRequest" },
            ["Operations"] = s_thresholdNames.Select((name, index) => new
            {
                method = "POST",
                path = "/Users",
                bulkId = "row-" + index,
                data = new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName = name,
                },
            }),
        };

        if (threshold.HasValue)
        {
            request.Add("failOnErrors", threshold.Value);
        }

        return SendAsync(
            HttpMethod.Post,
            "/lifecycle/Bulk",
            ThresholdActor,
            JsonSerializer.Serialize(request),
            cancellationToken);
    }

    [Theory]
    [InlineData(true, "200")]
    [InlineData(false, "201")]
    public async Task PostBulk_ForwardBulkIdInCustomExtension_ResolvesReferencesAndKeepsOrdinaryText(
        bool patch,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string actor = "cache";
        var mount = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/custom/");
        App.Services.GetRequiredService<Access>()
            .ServiceBase = mount;

        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            actor,
            """{"schemas":["urn:example:asset"],"label":"existing"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var before = await ReadAsync(created, cancellationToken);
        var id = before
            .RootElement
            .GetProperty("id")
            .GetString();

        var dependent = patch
            ? $$$"""
            {"method":"PATCH","path":"/Assets/{{{id}}}",
            "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","value":{"urn:example:asset:details:related":"bulkId:later",
             "urn:example:asset:details:colour":"bulkId:later"}}]}}
            """
            : """
            {"method":"POST","path":"/Assets","bulkId":"first","data":{"schemas":["urn:example:asset",
            "urn:example:asset:details"],
             "urn:example:asset:details":{"related":"bulkId:later","colour":"bulkId:later"}}}
            """;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "/custom/Bulk",
            actor,
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{{{dependent}}},
             {"method":"POST","path":"/Assets","bulkId":"later","data":{"schemas":["urn:example:asset"],
             "label":"target"}}]}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = await ReadAsync(response, cancellationToken);
        var rows = result.RootElement.GetProperty("Operations");
        Assert.Equal(
            status,
            rows[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "201",
            rows[1]
                .GetProperty("status")
                .GetString());

        var target = rows[1]
            .GetProperty("location")
            .GetString();

        var savedId = rows[0]
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        using var get = await SendAsync(HttpMethod.Get, "/custom/Assets/" + savedId, actor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        var details = stored.RootElement.GetProperty(s_details.Id);
        Assert.Equal(
            target,
            details
                .GetProperty("related")
                .GetString());

        Assert.Equal(
            "bulkId:later",
            details
                .GetProperty("colour")
                .GetString());
    }

    [Fact]
    public async Task GetServiceProviderConfig_BulkLimits_AdvertisesSupportAndLimits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLimitedBulk();

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            LifecycleRoot + "ServiceProviderConfig",
            LifecycleActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var config = await ReadAsync(discovery, cancellationToken);
        var bulk = config.RootElement.GetProperty("bulk");
        Assert.True(
            bulk
                .GetProperty("supported")
                .GetBoolean());

        Assert.Equal(
            4,
            bulk
                .GetProperty("maxOperations")
                .GetInt32());

        Assert.Equal(
            1024,
            bulk
                .GetProperty("maxPayloadSize")
                .GetInt32());
    }

    [Theory]
    [InlineData(true, "4 operations")]
    [InlineData(false, "1024")]
    public async Task PostBulk_OverTheOperationOrByteLimit_Returns413NamingTheLimit(
        bool extraOperation,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLimitedBulk();
        var payload = extraOperation
            ? OneIdentityBulk.Insert(
                OneIdentityBulk.LastIndexOf(']'),
                """,""" + """{"method":"DELETE","path":"/Users/missing"}""")
            : PadToBulkLimit(OneIdentityBulk) + " ";

        if (!(!extraOperation || Encoding.UTF8.GetByteCount(payload) < 1024))
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            LifecycleRoot + "Bulk",
            LifecycleActor,
            payload,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "413",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Contains(
            detail,
            error
                .RootElement
                .GetProperty("detail")
                .GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostBulk_CreateReplacePatchDeleteOfOneBulkIdAtTheByteLimit_ResolvesOneIdentityInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var mount = UseLimitedBulk();

        // Act
        using var response = await PostOneIdentityBulkAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:BulkResponse",
            Assert
                .Single(
                    document
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        var results = document.RootElement.GetProperty("Operations");
        Assert.Equal(
            ["201", "200", "200", "204"],
            results
                .EnumerateArray()
                .Select(op => op
                    .GetProperty("status")
                    .GetString())
                .ToArray());

        Assert.Equal(
            "local",
            results[0]
                .GetProperty("bulkId")
                .GetString());

        var id = Assert.IsType<string>(
            results[0]
                .GetProperty("response")
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        Assert.NotEqual("local", id);
        Assert.All(
            results.EnumerateArray(),
            op => Assert.Equal(
                new Uri(mount, LifecycleRoot + "Users/" + id).AbsoluteUri,
                op
                    .GetProperty("location")
                    .GetString()));
    }

    [Fact]
    public async Task PostBulk_CreateReplacePatchDeleteOfOneBulkId_ReturnsTheRepresentationAfterEachStep()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLimitedBulk();

        // Act
        using var response = await PostOneIdentityBulkAsync(cancellationToken);

        // Assert
        using var document = await ReadAsync(response, cancellationToken);
        var results = document.RootElement.GetProperty("Operations");
        var first = results[0]
            .GetProperty("response");

        Assert.Equal(
            "first",
            first
                .GetProperty("userName")
                .GetString());

        var replacement = results[1]
            .GetProperty("response");

        Assert.Equal(
            "replaced",
            replacement
                .GetProperty("userName")
                .GetString());

        Assert.False(replacement.TryGetProperty("externalId", out _));
        var patched = results[2]
            .GetProperty("response");

        Assert.Equal(
            "replaced",
            patched
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "reference",
            patched
                .GetProperty("externalId")
                .GetString());

        Assert.False(
            results[3]
                .TryGetProperty("response", out _));
    }

    [Fact]
    public async Task PostBulk_CreateReplacePatchDeleteOfOneBulkId_LeavesNoUserButJournalsEveryStep()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLimitedBulk();

        // Act
        using var response = await PostOneIdentityBulkAsync(cancellationToken);

        // Assert
        using var document = await ReadAsync(response, cancellationToken);
        var id = document
            .RootElement
            .GetProperty("Operations")[0]
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

        using var gone = await SendAsync(
            HttpMethod.Get,
            LifecycleRoot + "Users/" + id,
            LifecycleActor,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        Assert.False(
            await db
                .Set<ScimUser>()
                .AnyAsync(cancellationToken));

        Assert.Equal(
            4,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private Task<HttpResponseMessage> PostOneIdentityBulkAsync(
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        LifecycleRoot + "Bulk",
        LifecycleActor,
        PadToBulkLimit(OneIdentityBulk),
        cancellationToken);

    private Uri UseLimitedBulk()
    {
        var mount = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), LifecycleRoot);
        var access = App.Services.GetRequiredService<Access>();
        access.ServiceBase = mount;
        access.Capabilities = new ScimServiceCapabilities(
            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer authentication.")],
            patch: true,
            etag: true,
            bulkMaxOperations: 4,
            bulkMaxPayloadSize: 1024);

        return mount;
    }

    private static string PadToBulkLimit(
        string request
    ) => request + new string(' ', 1024 - Encoding.UTF8.GetByteCount(request));
}
