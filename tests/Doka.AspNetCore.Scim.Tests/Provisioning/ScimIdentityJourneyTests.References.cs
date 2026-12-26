namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string ManualReference = "../docs/start?lang=en#details";

    private const string DuplicatePhotos = """[{"type":"work","value":"photo?a=1#main"},"""
        + """{"type":"WORK","value":"https://test.example/scim/v2/photo?a=1#main"}]""";

    private int _referenceFetches;

    [Fact]
    public async Task PostGroup_RelativeMemberReference_ResolvesToTheUserLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (root, userUri, relative) = await CreateReferencedUserAsync(cancellationToken);

        // Act
        using var group = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "cache",
            MemberGroupBody(relative),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, group.StatusCode);
        using var groupBody = await ReadAsync(group, cancellationToken);
        var member = Assert.Single(
            groupBody
                .RootElement
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            userUri,
            new Uri(
                root,
                Assert.IsType<string>(
                    member
                        .GetProperty("$ref")
                        .GetString(),
                    exactMatch: false)));
    }

    [Fact]
    public async Task GetUser_ResolvedMemberReference_ReturnsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, userUri, relative) = await CreateReferencedUserAsync(cancellationToken);
        using var group = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "cache",
            MemberGroupBody(relative),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, group.StatusCode);

        // Act
        using var followed = await SendAsync(HttpMethod.Get, userUri.PathAndQuery, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, followed.StatusCode);
        using var person = await ReadAsync(followed, cancellationToken);
        Assert.Equal(
            "member",
            person
                .RootElement
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task GetUser_ResolvedMemberReferenceFromAnotherSource_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, userUri, relative) = await CreateReferencedUserAsync(cancellationToken);
        using var group = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "cache",
            MemberGroupBody(relative),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, group.StatusCode);

        // Act
        using var concealed = await SendAsync(HttpMethod.Get, userUri.PathAndQuery, "source-b", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, concealed.StatusCode);
    }

    [Theory]
    [InlineData("location")]
    [InlineData("parent")]
    [InlineData("v1")]
    public async Task SearchGroups_MemberReferenceFilterInAnyApiVersionForm_FindsTheGroup(
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (root, userUri, relative) = await CreateReferencedUserAsync(cancellationToken);
        using var group = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "cache",
            MemberGroupBody(relative),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, group.StatusCode);
        using var groupBody = await ReadAsync(group, cancellationToken);
        var target = form switch
        {
            "location" => userUri,
            "parent" => new Uri(root, "../" + relative),
            _ => new Uri(root, "../v1/" + relative),
        };

        var filter = "members.$ref eq " + JsonSerializer.Serialize(target.AbsoluteUri);

        // Act
        using var page = await SendAsync(
            HttpMethod.Get,
            "Groups?filter=" + Uri.EscapeDataString(filter),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        using var list = await ReadAsync(page, cancellationToken);
        var match = Assert.Single(
            list
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            groupBody
                .RootElement
                .GetProperty("id")
                .GetString(),
            match
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task DeleteUser_ResolvedMemberReference_RemovesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, userUri, relative) = await CreateReferencedUserAsync(cancellationToken);
        using var group = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "cache",
            MemberGroupBody(relative),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, group.StatusCode);

        // Act
        using var deleted = await SendAsync(HttpMethod.Delete, userUri.PathAndQuery, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var missing = await SendAsync(HttpMethod.Get, userUri.PathAndQuery, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private async Task<(Uri Root, Uri UserUri, string Relative)> CreateReferencedUserAsync(
        CancellationToken cancellationToken
    )
    {
        var root = Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false);
        App.Services.GetRequiredService<Access>()
            .ServiceBase = root;

        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        if (created.Headers.Location is not { } userUri)
        {
            throw new InvalidOperationException("The arranged value is no Uri.");
        }

        return (root, userUri, root
            .MakeRelativeUri(userUri)
            .ToString());
    }

    private static string MemberGroupBody(
        string relative
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"team",
        "members":[{"$ref":{{JsonSerializer.Serialize(relative)}}}]}
        """;

    [Fact]
    public async Task GetCustomSchema_ReferenceAttributes_PublishesTheExactTargetContract()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "/custom/Schemas/urn:example:asset",
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);
        var attributes = document
            .RootElement
            .GetProperty("attributes")
            .EnumerateArray()
            .ToDictionary(
                item => Assert.IsType<string>(
                    item
                        .GetProperty("name")
                        .GetString(),
                    exactMatch: false),
                StringComparer.Ordinal);

        Assert.False(
            attributes["label"]
                .TryGetProperty("referenceTypes", out _));

        AssertReferenceTargets(attributes["identifier"], ["uri"]);
        AssertReferenceTargets(attributes["manual"], ["external"]);
        AssertReferenceTargets(attributes["related"], ["Asset"]);
        AssertReferenceTargets(attributes["mixed"], ["external", "Asset"]);
    }

    private static void AssertReferenceTargets(
        JsonElement descriptor,
        string[] expected
    )
    {
        Assert.Equal(
            "reference",
            descriptor
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            expected,
            descriptor
                .GetProperty("referenceTypes")
                .EnumerateArray()
                .Select(value => value.GetString()));
    }

    [Fact]
    public async Task PostAsset_EachReferenceKind_StoresTheSubmittedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "cache",
            ReferenceAsset(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);
        using var loaded = await SendAsync(
            HttpMethod.Get,
            "/custom/Assets/"
            + receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            "cache",
            cancellationToken);

        using var stored = await ReadAsync(loaded, cancellationToken);
        Assert.Equal(
            "urn:example:manual:1",
            stored
                .RootElement
                .GetProperty("identifier")
                .GetString());

        Assert.Equal(
            ManualReference,
            stored
                .RootElement
                .GetProperty("manual")
                .GetString());

        Assert.Equal(
            "Assets/Reserved",
            stored
                .RootElement
                .GetProperty("related")
                .GetString());
    }

    [Theory]
    [InlineData("identifier eq \"urn:example:manual:1\"", 1)]
    [InlineData("manual eq \"https://test.example/scim/docs/start?lang=en#details\"", 1)]
    [InlineData("manual eq \"https://test.example/docs/start?lang=en#details\"", 0)]
    [InlineData("manual co \"?lang=en#\"", 1)]
    public async Task SearchAssets_ReferenceFilter_ComparesAgainstTheTrustedBaseWithoutFetching(
        string filter,
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateReferenceAssetAsync(cancellationToken);

        // Act
        var found = await CountAssetsAsync(filter, cancellationToken);

        // Assert
        Assert.Equal(count, found);
        Assert.Equal(0, Volatile.Read(ref _referenceFetches));
    }

    [Fact]
    public async Task SearchAssets_FilterOnAMixedReferenceWithTheObservedHostUrl_FindsTheAsset()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateReferenceAssetAsync(cancellationToken);
        var observed = App.Urls.Single() + "/reference-document";

        // Act
        var found = await CountAssetsAsync("mixed eq " + JsonSerializer.Serialize(observed), cancellationToken);

        // Assert
        Assert.Equal(1, found);
        Assert.Equal(0, Volatile.Read(ref _referenceFetches));
    }

    [Fact]
    public async Task PatchAsset_RelativeExternalReference_IsFoundByItsResolvedForm()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateReferenceAssetAsync(cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"manual",
            "value":"help?a=1#items"}]}
            """;

        // Act
        using var patch = await SendAsync(HttpMethod.Patch, target, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.Equal(
            1,
            await CountAssetsAsync("manual eq \"https://test.example/scim/v2/help?a=1#items\"", cancellationToken));

        Assert.Equal(0, Volatile.Read(ref _referenceFetches));
    }

    [Fact]
    public async Task SearchAssets_ExternalReferenceComparedWithAUrn_Returns400InvalidFilter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateReferenceAssetAsync(cancellationToken);

        // Act
        using var invalid = await SendAsync(
            HttpMethod.Get,
            "/custom/Assets?filter=" + Uri.EscapeDataString("manual eq \"urn:example:manual:1\""),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var failure = await ReadAsync(invalid, cancellationToken);
        Assert.Equal(
            "invalidFilter",
            failure
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    private string ReferenceAsset() => $$"""
        {"schemas":["urn:example:asset"],"identifier":"urn:example:manual:1","manual":"../docs/start?lang=en#details",
        "related":"Assets/Reserved","mixed":{{JsonSerializer.Serialize(App.Urls.Single() + "/reference-document")}}}
        """;

    private async Task<string> CreateReferenceAssetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "cache",
            ReferenceAsset(),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);

        return "/custom/Assets/"
            + body
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private async Task<int> CountAssetsAsync(
        string filter,
        CancellationToken cancellationToken
    )
    {
        using var page = await SendAsync(
            HttpMethod.Get,
            "/custom/Assets?filter=" + Uri.EscapeDataString(filter),
            "cache",
            cancellationToken);

        page.EnsureSuccessStatusCode();
        using var result = await ReadAsync(page, cancellationToken);

        return result
            .RootElement
            .GetProperty("totalResults")
            .GetInt32();
    }

    [Fact]
    public async Task PatchUserPhotos_RelativeAndAbsoluteValuesWithDifferentFragments_AreAcceptedAsDistinct()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreatePhotoUserAsync(cancellationToken);

        // Act
        using var validPatch = await PatchDistinctPhotosAsync(target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, validPatch.StatusCode);
        await AssertSecondPhotoAsync(target, cancellationToken);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task WriteUserPhotos_ValuesEqualAfterResolution_Returns400WithoutChange(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreatePhotoUserAsync(cancellationToken);
        using var validPatch = await PatchDistinctPhotosAsync(target, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, validPatch.StatusCode);
        const string replacement = $$"""{"schemas":"""
            + $$"""["urn:ietf:params:scim:schemas:core:2.0:"""
            + $$"""User"],"userName":"duplicate","photos":{{DuplicatePhotos}}}""";

        var (path, body) = method switch
        {
            "POST" => ("Users", replacement),
            "PUT" => (target, replacement),
            _ => (target, $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
                "path":"photos","value":{{DuplicatePhotos}}}]}
                """),
        };

        // Act
        using var duplicate = await SendAsync(new HttpMethod(method), path, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        await AssertSecondPhotoAsync(target, cancellationToken);
    }

    private async Task<string> CreatePhotoUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"test-photos","photos":[{"type":"work",
            "value":"photo?a=1#main"},{"type":"work","value":"photo?a=2#main"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var resource = await ReadAsync(created, cancellationToken);

        return "Users/"
            + resource
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private Task<HttpResponseMessage> PatchDistinctPhotosAsync(
        string target,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        target,
        "cache",
        """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"photos",
        "value":[{"type":"work","value":"photo?a=1#main"},{"type":"WORK",
        "value":"https://test.example/scim/v2/photo?a=1#other"}]}]}
        """,
        cancellationToken);

    private async Task AssertSecondPhotoAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        using var current = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        using var reloaded = await ReadAsync(current, cancellationToken);
        Assert.Equal(
            "https://test.example/scim/v2/photo?a=1#other",
            reloaded
                .RootElement
                .GetProperty("photos")[1]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData("manual", "urn:example:help")]
    [InlineData("manual", "https://docs.example/bad path")]
    [InlineData("identifier", "broken%2")]
    [InlineData("related", "urn:example:asset")]
    [InlineData("related", "Users/other")]
    [InlineData("mixed", "Users/other")]
    [InlineData("related", "https://test.example/another-source/Assets/1")]
    [InlineData("related", "https://other.invalid/scim/v2/Assets/1")]
    [InlineData("privateRelated", "Users/other")]
    public async Task PatchAsset_InvalidReferenceNextToAValidChange_RejectsTheWholeRequest(
        string field,
        string invalid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "cache",
            """{"schemas":["urn:example:asset"],"label":"prior"}""",
            cancellationToken);

        using var input = await ReadAsync(created, cancellationToken);
        var target = "/custom/Assets/"
            + input
                .RootElement
                .GetProperty("id")
                .GetString();

        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"label",
            "value":"changed"},{"op":"add","path":{{JsonSerializer.Serialize(field)}},
            "value":{{JsonSerializer.Serialize(invalid)}}}]}
            """;

        // Act
        using var patch = await SendAsync(HttpMethod.Patch, target, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, patch.StatusCode);
        using var loaded = await SendAsync(HttpMethod.Get, target, "cache", cancellationToken);
        using var after = await ReadAsync(loaded, cancellationToken);
        Assert.Equal(
            "prior",
            after
                .RootElement
                .GetProperty("label")
                .GetString());

        Assert.False(after.RootElement.TryGetProperty(field, out _));
    }

    [Theory]
    [InlineData("manual", "urn:example:help")]
    [InlineData("manual", "https://docs.example/bad path")]
    [InlineData("identifier", "broken%2")]
    [InlineData("related", "urn:example:asset")]
    [InlineData("related", "Users/other")]
    [InlineData("mixed", "Users/other")]
    [InlineData("related", "https://test.example/another-source/Assets/1")]
    [InlineData("related", "https://other.invalid/scim/v2/Assets/1")]
    [InlineData("privateRelated", "Users/other")]
    public async Task PostAsset_InvalidReference_Returns400(
        string field,
        string invalid
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = $$"""
            {"schemas":["urn:example:asset"],{{JsonSerializer.Serialize(field)}}:{{JsonSerializer.Serialize(invalid)}}}
            """;

        // Act
        using var badCreate = await SendAsync(HttpMethod.Post, "/custom/Assets", "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, badCreate.StatusCode);
    }
}
