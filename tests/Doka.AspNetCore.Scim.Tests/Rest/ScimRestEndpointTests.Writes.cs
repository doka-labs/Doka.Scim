using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string ReplacedAlice = """
        {"personnelNumber":"P-1","login":"alice","name":{"first":"Alicia"},"display":"Alicia"}
        """;

    [Fact]
    public async Task Put_KeyOfOneUser_ReplacesTheMappedFieldsAndKeepsTheUnmappedAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser + ""","title":"Engineer" """);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedAlice);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Alicia",
            answer
                .Body
                .GetProperty("name")
                .GetProperty("first")
                .GetString());

        Assert.False(
            answer
                .Body
                .GetProperty("name")
                .TryGetProperty("last", out _));

        Assert.False(answer.Body.TryGetProperty("department", out _));
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Engineer",
            user
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            "Alicia",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Put_KeyOfNoUser_CreatesTheUserUnderTheKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-7",
            cancellationToken,
            """{"login":"grace","name":{"first":"Grace","last":"Hopper"}}""");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(ScimProviderTestHost.BasePath + "/hr/users/P-7", answer.Location);
        Assert.Equal(
            "P-7",
            answer
                .Body
                .GetProperty("personnelNumber")
                .GetString());

        var read = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);
        Assert.Equal(
            "grace",
            read
                .Body
                .GetProperty("login")
                .GetString());
    }

    [Fact]
    public async Task Put_KeyOfNoUserForAChannelThatMayNotPost_Returns404AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        policy.DeniedOperations.Add(ScimProvisioningOperation.Create);
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace"}""");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Put_ChannelWithoutThePutGrant_Returns404AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        policy.DeniedOperations.Add(ScimProvisioningOperation.Replace);
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedAlice);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Patch_ChannelWithoutThePatchGrant_Returns404BeforeReadingTheBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        policy.DeniedOperations.Add(ScimProvisioningOperation.Patch);
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, "[]");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
    }

    [Fact]
    public async Task Put_KeyFieldNamingAnotherKey_Returns422AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"personnelNumber":"P-2","login":"mallory"}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal(
            "invalidValue",
            answer
                .Body
                .GetProperty("scimType")
                .GetString());

        Assert.Equal("The key field must name the addressed key.", Text(answer.Body, "detail"));
        Assert.Equal(GuideType + "invalid-row", Text(answer.Body, "type"));
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task Patch_MergePatch_ChangesOnlyTheNamedFieldsAndRemovesTheNullOnes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"department":null,"name":{"first":"Alicia"},"unmapped":null}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Alicia",
            answer
                .Body
                .GetProperty("name")
                .GetProperty("first")
                .GetString());

        Assert.Equal(
            "Smith",
            answer
                .Body
                .GetProperty("name")
                .GetProperty("last")
                .GetString());

        Assert.Equal(
            "Alice",
            answer
                .Body
                .GetProperty("display")
                .GetString());

        Assert.False(answer.Body.TryGetProperty("department", out _));
        Assert.False(answer.Body.TryGetProperty("unmapped", out _));
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Smith",
            user
                .GetProperty("name")
                .GetProperty("familyName")
                .GetString());
    }

    [Fact]
    public async Task Patch_NullForANestedObject_RemovesEveryFieldBelowIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, """{"name":null}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.False(answer.Body.TryGetProperty("name", out _));
        Assert.Equal(
            "Alice",
            answer
                .Body
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [InlineData("\"text\"")]
    [InlineData("[\"text\"]")]
    public async Task Patch_ValueThatIsNoObjectForANestedObject_Returns422AndKeepsEveryFieldBelowIt(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            $$"""{"display":"Changed","name":{{value}}}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("name")
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Patch_KeyOfNoUser_Returns404AndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-7", cancellationToken, """{"login":"grace"}""");

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, answer.Status);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Patch_ScimJsonMediaType_Returns415ProblemWithAcceptPatchAndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"display":"Changed"}""",
            "application/json");

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, answer.Status);
        Assert.Equal("application/merge-patch+json", answer.Headers["Accept-Patch"]);
        Assert.False(answer.Headers.ContainsKey("Accept-Encoding"));
        Assert.Equal("application/problem+json", answer.MediaType);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "Alice",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Patch_BodyThatIsNoObject_Returns422AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, "[]");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal(
            "The merge patch replaces the whole record by a value that is no JSON object.",
            answer
                .Body
                .GetProperty("detail")
                .GetString());

        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(
            "Alice",
            read
                .Body
                .GetProperty("display")
                .GetString());
    }

    [Fact]
    public async Task Put_BodyThatIsNoObject_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, "[]");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal(
            "The body must be one JSON object.",
            answer
                .Body
                .GetProperty("detail")
                .GetString());

        Assert.Equal(
            "invalidSyntax",
            answer
                .Body
                .GetProperty("scimType")
                .GetString());
    }
}
