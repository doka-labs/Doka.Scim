using System.Globalization;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string FirstUser = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"first"}""";

    private const string InitialUser = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"initial"}""";

    private const string UpdatedDisplayPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"displayName",
        "value":"updated"}]}
        """;

    private const string PercentSpellingsBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"DELETE","path":"/Users/a%2Fb"},
        {"method":"PATCH","path":"/Users/a%252fb","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"displayName","value":"lowercase"}]}}]}
        """;

    private static readonly string[] s_percentSpellings = ["a%2Fb", "a%2fb", "a/b"];

    public static TheoryData<string, string, string> OpaqueItemWrites { get; } = new()
    {
        { "u a/#?", "u%20a%2F%23%3F", "HEAD" },
        { "u a/#?", "u%20a%2F%23%3F", "PUT" },
        { "u a/#?", "u%20a%2F%23%3F", "PATCH" },
        { "a/%2Fb", "a%2F%252Fb", "HEAD" },
        { "a/%2Fb", "a%2F%252Fb", "PUT" },
        { "a/%2Fb", "a%2F%252Fb", "PATCH" },
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulk_DeleteWithAnUnescapedSpaceInThePath_RejectsThePartAsInvalidSyntax(
        bool preferAsync
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateNamedAccountAsync(cancellationToken);

        // Act
        using var malformed = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(BulkDelete("/Users/named account")) { Async = preferAsync },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, malformed.StatusCode);
        Assert.False(malformed.Headers.Contains("Set-Txn"));
        var part = Assert.Single(BulkParts(await ReadAsync(malformed, cancellationToken)));
        Assert.Equal("400", PartStatus(part));
        Assert.Equal(
            "invalidSyntax",
            part
                .GetProperty("response")
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulk_DeleteWithAnUnescapedSpaceInThePath_KeepsTheUser(
        bool preferAsync
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateNamedAccountAsync(cancellationToken);

        // Act
        using var malformed = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(BulkDelete("/Users/named account")) { Async = preferAsync },
            cancellationToken);

        // Assert
        using var retained = await SendAsync(HttpMethod.Get, "Users/named%20account", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retained.StatusCode);
    }

    [Fact]
    public async Task PostBulk_DeleteWithAnEscapedSpaceInThePath_RemovesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateNamedAccountAsync(cancellationToken);

        // Act
        using var valid = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            BulkDelete("/Users/named%20account"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal("204", PartStatus(Assert.Single(BulkParts(await ReadAsync(valid, cancellationToken)))));
        using var removed = await SendAsync(HttpMethod.Get, "Users/named%20account", cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
    }

    [Theory]
    [InlineData("AsyncResults/00000000000000000000000000000000")]
    [InlineData("AsyncResults/00000000000000000000000000000000/0")]
    public async Task OptionsAsyncResult_AnyCompletionLocation_Returns204AllowingOnlyTheReadMethods(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var options = await SendAsync(HttpMethod.Options, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, options.StatusCode);
        Assert.Equal(["GET", "HEAD", "OPTIONS"], options.Content.Headers.Allow.Order(StringComparer.Ordinal));
        Assert.Empty(await options.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData("AsyncResults/00000000000000000000000000000000")]
    [InlineData("AsyncResults/00000000000000000000000000000000/0")]
    public async Task DeleteAsyncResult_AnyCompletionLocation_Returns405WithTheAllowHeaderOfOptions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var options = await SendAsync(HttpMethod.Options, target, cancellationToken);

        // Act
        using var wrong = await SendAsync(HttpMethod.Delete, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrong.StatusCode);
        Assert.Equal(options.Content.Headers.Allow, wrong.Content.Headers.Allow);
    }

    [Theory]
    [InlineData("AsyncResults/00000000000000000000000000000000", "DELETE", HttpStatusCode.MethodNotAllowed)]
    [InlineData("AsyncResults/00000000000000000000000000000000", "UNKNOWN", HttpStatusCode.NotImplemented)]
    [InlineData("AsyncResults/00000000000000000000000000000000/0", "DELETE", HttpStatusCode.MethodNotAllowed)]
    [InlineData("AsyncResults/00000000000000000000000000000000/0", "UNKNOWN", HttpStatusCode.NotImplemented)]
    public async Task RequestAsyncResult_UnsupportedMethod_ReturnsAScimErrorWithItsStatus(
        string target,
        string method,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(new HttpMethod(method), target, cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            ((int)status).ToString(CultureInfo.InvariantCulture),
            (await ReadAsync(response, cancellationToken))
            .GetProperty("status")
            .GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostUser_AtAnItemUrl_Returns405WithoutAllowingPost(
        bool existing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateInitialUserAsync(cancellationToken);

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Users/"
            + (existing
                ? id
                : "unassigned"),
            InitialUser,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, refused.StatusCode);
        Assert.DoesNotContain("POST", refused.Content.Headers.Allow);
    }

    [Fact]
    public async Task PostUser_AtAnUnassignedItemUrl_CreatesNothingThere()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateInitialUserAsync(cancellationToken);

        // Act
        using var refused = await SendAsync(HttpMethod.Post, "Users/unassigned", InitialUser, cancellationToken);

        // Assert
        using var missing = await SendAsync(HttpMethod.Get, "Users/unassigned", cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task PostBulk_PatchOfAnExistingUser_Returns200ForThePart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateInitialUserAsync(cancellationToken);

        // Act
        using var bulk = await SendAsync(HttpMethod.Post, "Bulk", CommittedDisplayBulk(id), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        Assert.Equal("200", PartStatus(Assert.Single(BulkParts(await ReadAsync(bulk, cancellationToken)))));
    }

    [Fact]
    public async Task PostSearch_AfterABulkPatch_FindsTheUserByItsNewDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateInitialUserAsync(cancellationToken);
        using var bulk = await SendAsync(HttpMethod.Post, "Bulk", CommittedDisplayBulk(id), cancellationToken);
        RequireOutcome(HttpStatusCode.OK, bulk.StatusCode);

        // Act
        using var search = await SendAsync(
            HttpMethod.Post,
            "Users/.search",
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"filter":"displayName eq \"committed\""}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        Assert.Equal(
            id,
            Assert
                .Single(
                    (await ReadAsync(search, cancellationToken))
                    .GetProperty("Resources")
                    .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData(".search")]
    [InlineData(".SEARCH")]
    [InlineData(".Search")]
    public async Task PostUser_HostAllocatesTheSearchSegmentAsId_Returns500ScimError(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => id), cancellationToken);

        // Act
        using var refused = await SendAsync(HttpMethod.Post, "Users", FirstUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, refused.StatusCode);
        Assert.Equal("application/scim+json", refused.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(".search")]
    [InlineData(".SEARCH")]
    [InlineData(".Search")]
    public async Task PostSearch_AfterASearchSegmentIdWasRefused_FindsNoUser(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RefuseSearchSegmentIdAsync(id, cancellationToken);

        // Act
        using var searched = await SendAsync(
            HttpMethod.Post,
            "Users/.search",
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"filter":"userName eq \"first\""}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, searched.StatusCode);
        Assert.Equal(
            0,
            (await ReadAsync(searched, cancellationToken))
            .GetProperty("totalResults")
            .GetInt32());
    }

    [Theory]
    [InlineData(".search")]
    [InlineData(".SEARCH")]
    [InlineData(".Search")]
    public async Task PostUser_DefaultIdsAfterASearchSegmentIdWasRefused_Returns201(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RefuseSearchSegmentIdAsync(id, cancellationToken);

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", FirstUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Theory]
    [InlineData("u a/#?", "u%20a%2F%23%3F")]
    [InlineData("a/%2Fb", "a%2F%252Fb")]
    public async Task PostUser_OpaqueId_ReturnsTheEscapedItemLocation(
        string id,
        string segment
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => id), cancellationToken);

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", FirstUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var location = Assert.IsType<Uri>(created.Headers.Location);
        Assert.EndsWith("/Users/" + segment, location.AbsolutePath, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(OpaqueItemWrites))]
    public async Task RequestUser_AtTheEscapedOpaqueItemUrl_Returns200(
        string id,
        string segment,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateOpaqueItemUserAsync(id, cancellationToken);

        // Act
        using var response = method switch
        {
            "HEAD" => await SendAsync(HttpMethod.Head, "Users/" + segment, cancellationToken),
            "PUT" => await SendAsync(HttpMethod.Put, "Users/" + segment, FirstUser, cancellationToken),
            _ => await SendAsync(HttpMethod.Patch, "Users/" + segment, UpdatedDisplayPatch, cancellationToken),
        };

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("u a/#?", "u%20a%2F%23%3F")]
    [InlineData("a/%2Fb", "a%2F%252Fb")]
    public async Task GetUser_PatchedAtTheEscapedOpaqueItemUrl_ReturnsTheUpdatedUser(
        string id,
        string segment
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateOpaqueItemUserAsync(id, cancellationToken);
        using var patch = await SendAsync(HttpMethod.Patch, "Users/" + segment, UpdatedDisplayPatch, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, patch.StatusCode);

        // Act
        using var read = await SendAsync(HttpMethod.Get, "Users/" + segment, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var document = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            id,
            document
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "updated",
            document
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [InlineData("u a/#?", "u%20a%2F%23%3F")]
    [InlineData("a/%2Fb", "a%2F%252Fb")]
    public async Task GetUser_MemberReferencedByItsOpaqueLocation_ListsTheGroup(
        string id,
        string segment
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await CreateOpaqueItemUserAsync(id, cancellationToken);
        using var group = await SendAsync(
            HttpMethod.Post,
            "Groups",
            $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Parent",
            "members":[{"$ref":"{{location.AbsoluteUri}}","value":"{{id}}"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, group.StatusCode);

        // Act
        using var read = await SendAsync(HttpMethod.Get, "Users/" + segment, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(
            "parent",
            Assert
                .Single(
                    (await ReadAsync(read, cancellationToken))
                    .GetProperty("groups")
                    .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task PostUser_SlashInTheIdNextToPercentSpellings_ReturnsTheEncodedSlashLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithPercentSpellingIdsAsync(cancellationToken);
        await CreatePercentSpellingUserAsync("first", cancellationToken);
        await CreatePercentSpellingUserAsync("second", cancellationToken);

        // Act
        using var slash = await SendAsync(HttpMethod.Post, "Users", PercentSpellingUser("third"), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, slash.StatusCode);
        Assert.EndsWith(
            "/Users/a%2Fb",
            Assert.IsType<Uri>(slash.Headers.Location, exactMatch: false)
                .AbsolutePath,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetUser_LowercaseEncodedSlash_ReturnsTheUserWhoseIdHasASlash()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreatePercentSpellingUsersAsync(cancellationToken);

        // Act
        using var direct = await SendAsync(HttpMethod.Get, "Users/a%2fb?attributes=id,userName", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        var third = await ReadAsync(direct, cancellationToken);
        Assert.Equal(
            "a/b",
            third
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "third",
            third
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task GetUser_LiteralSlashInThePath_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreatePercentSpellingUsersAsync(cancellationToken);

        // Act
        using var separate = await SendAsync(HttpMethod.Get, "Users/a/b", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, separate.StatusCode);
    }

    [Fact]
    public async Task PostBulk_EncodedSlashDeleteAndDoubleEncodedPatch_ApplyToTheirOwnUsers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreatePercentSpellingUsersAsync(cancellationToken);

        // Act
        using var bulk = await SendAsync(HttpMethod.Post, "Bulk", PercentSpellingsBulk, cancellationToken);

        // Assert
        Assert.Equal(
            ["204", "200"],
            BulkParts(await ReadAsync(bulk, cancellationToken))
                .Select(PartStatus));

        using var deleted = await SendAsync(HttpMethod.Get, "Users/a%2Fb", cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
    }

    [Theory]
    [InlineData("a%2Fb", false)]
    [InlineData("a%2fb", true)]
    public async Task GetUser_PercentSpellingAfterTheBulk_ReturnsItsOwnUser(
        string spelling,
        bool patched
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreatePercentSpellingUsersAsync(cancellationToken);
        using var bulk = await SendAsync(HttpMethod.Post, "Bulk", PercentSpellingsBulk, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, bulk.StatusCode);

        // Act
        using var read = await SendAsync(HttpMethod.Get, "Users/" + Uri.EscapeDataString(spelling), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var document = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            spelling,
            document
                .GetProperty("id")
                .GetString());

        Assert.Equal(patched, document.TryGetProperty("displayName", out _));
    }

    private static string BulkDelete(
        string path
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"DELETE",
        "path":"{{path}}"}]}
        """;

    private static string CommittedDisplayBulk(
        string? id
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"PATCH","path":"/Users/{{id}}","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"displayName","value":"committed"}]} }]}
        """;

    private static string PercentSpellingUser(
        string name
    ) => $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{name}}"}""";

    private async Task CreateNamedAccountAsync(
        CancellationToken cancellationToken
    )
    {
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => "named account"), cancellationToken);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
    }

    private async Task<string?> CreateInitialUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", InitialUser, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();
    }

    private async Task RefuseSearchSegmentIdAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator((_, _, _) => id), cancellationToken);
        using var refused = await SendAsync(HttpMethod.Post, "Users", FirstUser, cancellationToken);
        RequireOutcome(HttpStatusCode.InternalServerError, refused.StatusCode);
        await RestartWithIdsAsync(() => ScimResourceIdAllocator.Default, cancellationToken);
    }

    /// <summary>Creates a user under the opaque id; every later allocation returns the group id "parent".</summary>
    private async Task<Uri> CreateOpaqueItemUserAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        var recorder = new IdAllocationRecorder(call => call == 1
            ? id
            : "parent");

        await RestartWithIdsAsync(() => new ScimResourceIdAllocator(recorder.Allocate), cancellationToken);
        using var created = await SendAsync(HttpMethod.Post, "Users", FirstUser, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return created.Headers.Location ?? throw new InvalidOperationException("The arranged value is missing.");
    }

    private async Task RestartWithPercentSpellingIdsAsync(
        CancellationToken cancellationToken
    )
    {
        var recorder = new IdAllocationRecorder(call => s_percentSpellings[call - 1]);
        await RestartWithIdsAsync(() => new ScimResourceIdAllocator(recorder.Allocate), cancellationToken);
    }

    private async Task CreatePercentSpellingUserAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", PercentSpellingUser(name), cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
    }

    /// <summary>Creates the users "first", "second" and "third" under the ids "a%2Fb", "a%2fb" and "a/b".</summary>
    private async Task CreatePercentSpellingUsersAsync(
        CancellationToken cancellationToken
    )
    {
        await RestartWithPercentSpellingIdsAsync(cancellationToken);
        foreach (var name in new[] { "first", "second", "third" })
        {
            await CreatePercentSpellingUserAsync(name, cancellationToken);
        }
    }
}
