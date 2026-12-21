namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string ProjectionRequest = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","bulkId":"new-user","path":"/Users","data":{
        "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"projected","displayName":"Visible",
        "title":"Stored"}},
        {"method":"DELETE","path":"/Users/missing"}]}
        """;

    [Theory]
    [InlineData("attributes=displayName,meta.version")]
    [InlineData("attributes=displayName&attributes=meta.version")]
    [InlineData("excludedAttributes=userName,title")]
    [InlineData("excludedAttributes=userName&excludedAttributes=title")]
    public async Task PostBulk_QueryProjection_ProjectsCreatedResourcesAndKeepsOperationMetadataAndErrors(
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk?" + query, ProjectionRequest, cancellationToken);
        var operations = reply.Operations;
        var created = operations[0];
        var resource = created.GetProperty("response");
        var version = Text(created, "version");
        var failed = operations[1];
        var error = failed.GetProperty("response");

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:BulkResponse",
            Assert
                .Single(
                    reply
                        .Root
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(2, operations.GetArrayLength());
        Assert.Equal("201", Text(created, "status"));
        Assert.Equal("POST", Text(created, "method"));
        Assert.Equal("new-user", Text(created, "bulkId"));
        Assert.Equal("Visible", Text(resource, "displayName"));
        Assert.False(resource.TryGetProperty("userName", out _));
        Assert.False(resource.TryGetProperty("title", out _));
        Assert.Equal(
            ScimIdentitySchemas.User.Id,
            Assert
                .Single(
                    resource
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("https://bulk.example/scim/Users/" + Text(resource, "id"), Text(created, "location"));
        Assert.False(string.IsNullOrEmpty(version));
        Assert.Equal(version, Text(resource.GetProperty("meta"), "version"));
        Assert.Equal("404", Text(failed, "status"));
        Assert.Equal("DELETE", Text(failed, "method"));
        Assert.Equal("https://bulk.example/scim/Users/missing", Text(failed, "location"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("404", Text(error, "status"));
        Assert.False(string.IsNullOrEmpty(Text(error, "detail")));
    }

    [Theory]
    [InlineData("attributes=displayName,meta.version")]
    [InlineData("attributes=displayName&attributes=meta.version")]
    [InlineData("excludedAttributes=userName,title")]
    [InlineData("excludedAttributes=userName&excludedAttributes=title")]
    public async Task GetUser_AfterProjectedBulkCreate_ReturnsTheAttributesOutsideTheProjection(
        string query
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        using var created = await host.ArrangeEnvelopeAsync("Bulk?" + query, ProjectionRequest, cancellationToken);
        var id = ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[0]);

        // Act
        using var current = await host.GetJsonAsync("Users/" + id, cancellationToken);

        // Assert
        Assert.Equal("Stored", Text(current.RootElement, "title"));
        Assert.Equal("projected", Text(current.RootElement, "userName"));
    }

    [Fact]
    public async Task PostBulk_ConflictingQueryProjection_Returns400BeforeAnyMutation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var reply = await host.PostEnvelopeAsync(
            "Bulk?attributes=displayName&excludedAttributes=title",
            ProjectionRequest,
            cancellationToken);

        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("400", Text(reply.Root, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    reply
                        .Root
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }
}
