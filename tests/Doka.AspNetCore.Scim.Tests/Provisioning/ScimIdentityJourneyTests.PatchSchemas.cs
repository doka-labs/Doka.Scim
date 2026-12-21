namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PatchSchemasMount = "/lifecycle/";
    private const string PatchSchemasActor = "cache-no-store";

    private const string DuplicateSchemaPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp","urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"title","value":"changed"}]}
        """;

    [Fact]
    public async Task PatchUser_DuplicatePatchSchema_Returns400InvalidSyntax()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _, _) = await CreatePatchSchemasUserAsync(cancellationToken);

        // Act
        using var response = await SendDuplicateSchemaPatchAsync(id, false, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var result = await ReadAsync(response, cancellationToken);
        AssertInvalidSyntaxError(result.RootElement);
    }

    [Fact]
    public async Task PostBulk_PatchWithADuplicatePatchSchema_RejectsTheOperationWithInvalidSyntax()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _, _) = await CreatePatchSchemasUserAsync(cancellationToken);

        // Act
        using var response = await SendDuplicateSchemaPatchAsync(id, true, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = await ReadAsync(response, cancellationToken);
        AssertInvalidSyntaxError(
            result
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("response"));
    }

    // WHY: Rollback contract: a patch refused for its duplicate schema, direct or in bulk, must leave the stored user
    // and its version untouched.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchUser_DuplicatePatchSchema_KeepsTheStoredUserAndVersion(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, tag, baseline) = await CreatePatchSchemasUserAsync(cancellationToken);

        // Act
        using var response = await SendDuplicateSchemaPatchAsync(id, bulk, cancellationToken);

        // Assert
        using var after = await SendAsync(
            HttpMethod.Get,
            PatchSchemasMount + "Users/" + id,
            PatchSchemasActor,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        using var persisted = await ReadAsync(after, cancellationToken);
        Assert.True(JsonElement.DeepEquals(baseline, persisted.RootElement));
        Assert.Equal(tag, after.Headers.ETag);
    }

    private static void AssertInvalidSyntaxError(
        JsonElement error
    )
    {
        Assert.Equal(
            "400",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "invalidSyntax",
            error
                .GetProperty("scimType")
                .GetString());
    }

    private async Task<(string Id, EntityTagHeaderValue Tag, JsonElement Baseline)> CreatePatchSchemasUserAsync(
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<Access>()
            .ServiceBase = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), PatchSchemasMount);

        using var created = await SendAsync(
            HttpMethod.Post,
            PatchSchemasMount + "Users",
            PatchSchemasActor,
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"patch-schemas","title":"original"}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        if (created.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value created.Headers.ETag is missing.");
        }

        using var baseline = await ReadAsync(created, cancellationToken);

        return (Assert.IsType<string>(
            baseline
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false), created.Headers.ETag, baseline.RootElement.Clone());
    }

    private Task<HttpResponseMessage> SendDuplicateSchemaPatchAsync(
        string id,
        bool bulk,
        CancellationToken cancellationToken
    ) => bulk
        ? SendAsync(
            HttpMethod.Post,
            PatchSchemasMount + "Bulk",
            PatchSchemasActor,
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
             "Operations":[{"method":"PATCH","path":"/Users/{{{id}}}","data":{{{DuplicateSchemaPatch}}}}]}
            """,
            cancellationToken)
        : SendAsync(
            HttpMethod.Patch,
            PatchSchemasMount + "Users/" + id,
            PatchSchemasActor,
            DuplicateSchemaPatch,
            cancellationToken);
}
