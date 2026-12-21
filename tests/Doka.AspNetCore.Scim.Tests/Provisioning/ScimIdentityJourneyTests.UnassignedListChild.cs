namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EmailActor = "source-a";
    private const string EmployeeEmail = "employee@example.com";

    private const string NewEmailThenFilteredReplacement = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
        {"op":"replace","path":"emails.value","value":"employee@example.com"},
        {"op":"replace","path":"emails[type eq \"work\"].value","value":"work@example.com"}]}
        """;

    [Fact]
    public async Task PatchUser_NewEmailThenFilteredReplacementWithoutTarget_Returns400NoTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateEmailUserAsync(
            """{"schemas":""" + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"email-rollback"}""",
            cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Patch,
            path,
            EmailActor,
            NewEmailThenFilteredReplacement,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "noTarget",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: the email created by the first operation must not survive the failed filtered
    // replacement, so the user keeps its version and representation.
    [Fact]
    public async Task PatchUser_NewEmailThenFilteredReplacementWithoutTarget_RollsBackTheNewEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateEmailUserAsync(
            """{"schemas":""" + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"email-rollback"}""",
            cancellationToken);

        using var before = await SendAsync(HttpMethod.Get, path, EmailActor, cancellationToken);
        using var original = await ReadAsync(before, cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Patch,
            path,
            EmailActor,
            NewEmailThenFilteredReplacement,
            cancellationToken);

        // Assert
        using var after = await SendAsync(HttpMethod.Get, path, EmailActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
        using var stored = await ReadAsync(after, cancellationToken);
        Assert.True(JsonElement.DeepEquals(original.RootElement, stored.RootElement));
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchUser_UnfilteredEmailValueOnAnEmptyList_CreatesTheEmail(
        string op
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateEmptyEmailUserAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, EmailActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            path,
            EmailActor,
            EmailValuePatch(op, "emails.value"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = await ReadAsync(response, cancellationToken);
        using var get = await SendAsync(HttpMethod.Get, path, EmailActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.NotEqual(before.Headers.ETag, get.Headers.ETag);
        Assert.Equal(response.Headers.ETag, get.Headers.ETag);
        var item = Assert.Single(
            stored
                .RootElement
                .GetProperty("emails")
                .EnumerateArray());

        Assert.Equal(
            EmployeeEmail,
            item
                .GetProperty("value")
                .GetString());

        Assert.True(
            JsonElement.DeepEquals(result.RootElement.GetProperty("emails"), stored.RootElement.GetProperty("emails")));
    }

    // WHY: Rollback contract: a filtered replacement without a matching email must fail and leave the user's version
    // and representation unchanged.
    [Fact]
    public async Task PatchUser_FilteredEmailValueOnAnEmptyList_Returns400NoTargetWithoutChanges()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateEmptyEmailUserAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, EmailActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        using var original = await ReadAsync(before, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            path,
            EmailActor,
            EmailValuePatch("replace", "emails[type eq \"work\"].value"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var result = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "noTarget",
            result
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var get = await SendAsync(HttpMethod.Get, path, EmailActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.Equal(before.Headers.ETag, get.Headers.ETag);
        Assert.True(JsonElement.DeepEquals(original.RootElement, stored.RootElement));
    }

    [Fact]
    public async Task PostUser_EmptyEmailList_OmitsTheEmails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateEmptyEmailUserAsync(cancellationToken);

        // Act
        using var before = await SendAsync(HttpMethod.Get, path, EmailActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        using var original = await ReadAsync(before, cancellationToken);
        Assert.False(original.RootElement.TryGetProperty("emails", out _));
    }

    private static string EmailValuePatch(
        string op,
        string attribute
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_patchSchemas,
            Operations = new[]
            {
                new
                {
                    op,
                    path = attribute,
                    value = EmployeeEmail,
                },
            },
        });

    private Task<string> CreateEmptyEmailUserAsync(
        CancellationToken cancellationToken
    ) => CreateEmailUserAsync(
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"email-journey","emails":[]}""",
        cancellationToken);

    private async Task<string> CreateEmailUserAsync(
        string body,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync("Users", body, EmailActor, cancellationToken);

        return "Users/" + id;
    }
}
