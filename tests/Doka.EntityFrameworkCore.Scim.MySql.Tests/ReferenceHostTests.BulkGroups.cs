using System.Net.Http.Headers;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const string BulkMemberRequest = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
          {"method":"POST","path":"/Users","bulkId":"member","data":{
            "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bulk-member",
            "groups":[{"value":"bulkId:missing"}]}},
          {"method":"PUT","path":"/Users/bulkId:member","data":{
            "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bulk-updated",
            "groups":[{"$ref":"bulkId:missing"}]}}]}
        """;

    private static readonly string[] s_patchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostBulk_UserCreatedAndReplacedThroughItsBulkId_ReturnsBothResultsWithoutTheExcludedUserName(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await SendBulkMemberAsync(host);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        var operations = body
            .RootElement
            .GetProperty("Operations")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            ["201", "200"],
            operations.Select(operation => operation
                .GetProperty("status")
                .GetString()));

        Assert.All(
            operations,
            operation =>
            {
                var representation = operation.GetProperty("response");
                Assert.False(representation.TryGetProperty("userName", out _));
                Assert.False(
                    string.IsNullOrEmpty(
                        representation
                            .GetProperty("id")
                            .GetString()));
            });
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetUser_BulkMemberWithMissingGroupReferences_HasTheReplacedNameAndNoMembership(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var memberId = await CreateBulkMemberAsync(host);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "Users/" + memberId,
            "bulk-writer",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var member = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            "bulk-updated",
            member
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.Empty(
            member.RootElement.TryGetProperty("groups", out var memberships)
                ? memberships
                    .EnumerateArray()
                    .ToArray()
                : []);

        var memberKey = await host.ReadStoreAsync(db => db
            .Set<ScimResourceRecord>()
            .Where(row => row.TenantId == "tenant-a" && row.SourceId == "directory" && row.Id == memberId)
            .Select(row => row.StorageKey)
            .SingleAsync(TestCancellationToken));

        Assert.False(
            await host.ReadStoreAsync(db => db
                .Set<ScimGroupMemberRecord>()
                .AnyAsync(row => row.MemberKey == memberKey, TestCancellationToken)));

        Assert.False(
            await host.ReadStoreAsync(db => db
                .Set<ScimGroupAffiliationRecord>()
                .AnyAsync(row => row.MemberKey == memberKey, TestCancellationToken)));
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task DeleteUser_GroupOnlyClient_Returns404(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var memberId = await CreateBulkMemberAsync(host);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Delete,
            "Users/" + memberId,
            "group-only",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetServiceProviderConfig_GroupOnlyClient_DoesNotAdvertisePasswordChange(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "ServiceProviderConfig",
            "group-only",
            TestCancellationToken);

        // Assert
        using var document = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.False(
            document
                .RootElement
                .GetProperty("changePassword")
                .GetProperty("supported")
                .GetBoolean());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task GetResourceTypes_GroupOnlyClient_ListsOnlyGroup(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "ResourceTypes", "group-only", TestCancellationToken);

        // Assert
        using var types = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            "Group",
            Assert
                .Single(
                    types
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("name")
                .GetString());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PostGroups_GroupOnlyClient_Returns201(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "Groups",
            "group-only",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"type-scoped-group"}""",
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PatchGroup_RemovingADirectMemberThatStaysNested_KeepsOnlyTheInnerGroupAsMember(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var nesting = await ArrangeNestedMemberAsync(host);

        // Act
        using var response = await RemoveDirectMemberAsync(host, nesting);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var group = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        Assert.Equal(
            nesting.Inner,
            Assert
                .Single(
                    group
                        .RootElement
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData("migrated")]
    [InlineData("current")]
    public async Task PatchGroup_RemovingADirectMemberThatStaysNested_ChangesTheUserETagAndKeepsBothAffiliations(
        string store
    )
    {
        // Arrange
        await using var host = await ReferenceHost.StartAsync(this, store);
        var nesting = await ArrangeNestedMemberAsync(host);

        // Act
        using var response = await RemoveDirectMemberAsync(host, nesting);

        // Assert
        using var after = await host.SendAsync(HttpMethod.Get, nesting.UserPath, "bulk-writer", TestCancellationToken);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.NotNull(after.Headers.ETag);
        Assert.NotEqual(nesting.Tag, after.Headers.ETag);
        using var user = await ReferenceHost.ParseAsync(after, TestCancellationToken);
        var affiliations = user
            .RootElement
            .GetProperty("groups")
            .EnumerateArray()
            .Select(link => (link
                .GetProperty("value")
                .GetString(), link
                .GetProperty("type")
                .GetString()))
            .OrderBy(link => link.Item2, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal([(nesting.Inner, "direct"), (nesting.Outer, "indirect")], affiliations);
    }

    private static Task<HttpResponseMessage> SendBulkMemberAsync(
        ReferenceHost host
    ) => host.SendAsync(
        HttpMethod.Post,
        "Bulk?excludedAttributes=userName",
        "bulk-writer",
        BulkMemberRequest,
        TestCancellationToken);

    /// <summary>Creates and replaces a user through one Bulk request and returns its id.</summary>
    private static async Task<string> CreateBulkMemberAsync(
        ReferenceHost host
    )
    {
        using var response = await SendBulkMemberAsync(host);
        response.EnsureSuccessStatusCode();
        using var body = await ReferenceHost.ParseAsync(response, TestCancellationToken);
        var location = body
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("location")
                .GetString()
            ?? throw new InvalidOperationException("The Bulk creation has no location.");

        return new Uri(location).Segments[^1];
    }

    /// <summary>
    /// Puts the Bulk member into an inner group, puts the inner group and the member into an outer group, and reads
    /// the entity tag of the member.
    /// </summary>
    private static async Task<NestedMember> ArrangeNestedMemberAsync(
        ReferenceHost host
    )
    {
        var userId = await CreateBulkMemberAsync(host);
        var inner = await host.CreateAsync("Groups", "bulk-writer", NestedGroup("inner", [userId]));
        var outer = await host.CreateAsync("Groups", "bulk-writer", NestedGroup("outer", [inner, userId]));
        using var before = await host.SendAsync(
            HttpMethod.Get,
            "Users/" + userId,
            "bulk-writer",
            TestCancellationToken);

        before.EnsureSuccessStatusCode();
        var tag = before.Headers.ETag ?? throw new InvalidOperationException("The member has no entity tag.");

        return new NestedMember(userId, inner, outer, tag);
    }

    private static Task<HttpResponseMessage> RemoveDirectMemberAsync(
        ReferenceHost host,
        NestedMember nesting
    ) => host.SendAsync(
        HttpMethod.Patch,
        "Groups/" + nesting.Outer,
        "bulk-writer",
        JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "remove",
                        path = "members[value eq " + JsonSerializer.Serialize(nesting.UserId) + "]",
                    },
                },
            }),
        TestCancellationToken);

    private static string NestedGroup(
        string name,
        string[] members
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.Group.Id },
            displayName = name,
            members = members.Select(id => new { value = id }),
        });

    /// <summary>The member, the inner and outer groups, and the entity tag of the member before the change.</summary>
    private sealed record NestedMember(
        string UserId,
        string Inner,
        string Outer,
        EntityTagHeaderValue Tag
    )
    {
        internal string UserPath => "Users/" + UserId;
    }
}
