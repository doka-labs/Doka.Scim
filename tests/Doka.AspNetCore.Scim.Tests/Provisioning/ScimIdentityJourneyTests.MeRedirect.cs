namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string SubjectUser = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}""";

    private const string SubjectPatch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"updated"}]}""";

    [Fact]
    public async Task PostMe_NewSubject_ReturnsTheUserLocationInHeadersAndMeta()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<SubjectBinding>()
            .SubjectKey = "stable-subject";

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Me", "source-a", SubjectUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        var expected = new Uri(
            "https://test.example/scim/v2/Users/"
            + body
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.Equal(expected, created.Headers.Location);
        Assert.Equal(expected, created.Content.Headers.ContentLocation);
        Assert.Equal(
            expected.AbsoluteUri,
            body
                .RootElement
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task ReadMe_IfNoneMatchTheCurrentVersion_ReturnsNotModifiedAtTheUserLocation(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (expected, tag) = await CreateBoundSubjectAsync(false, cancellationToken);

        // Act
        using var response = await ReadMeIfNoneMatchAsync(method, "source-a", tag, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
        Assert.Equal(expected, response.Content.Headers.ContentLocation);
        Assert.Equal(tag, response.Headers.ETag);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task ReadMe_OtherTenant_Returns404WithoutLocationOrValidator(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, tag) = await CreateBoundSubjectAsync(false, cancellationToken);

        // Act
        using var response = await ReadMeIfNoneMatchAsync(method, "tenant-b", tag, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.Null(response.Headers.ETag);
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("PUT", false)]
    [InlineData("PATCH", false)]
    public async Task SendToMe_RepresentationResponse_ReturnsTheUserLocationInHeadersAndMeta(
        string method,
        bool minimalPatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (expected, _) = await CreateBoundSubjectAsync(minimalPatch, cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(method),
            "Me",
            "source-a",
            SubjectRequestBody(method),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
        Assert.Equal(expected, response.Content.Headers.ContentLocation);
        using var result = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            expected.AbsoluteUri,
            result
                .RootElement
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());
    }

    [Theory]
    [InlineData("HEAD", false, HttpStatusCode.OK)]
    [InlineData("PATCH", true, HttpStatusCode.NoContent)]
    [InlineData("DELETE", false, HttpStatusCode.NoContent)]
    public async Task SendToMe_BodylessResponse_ReturnsTheUserLocationWithoutContent(
        string method,
        bool minimalPatch,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (expected, _) = await CreateBoundSubjectAsync(minimalPatch, cancellationToken);

        // Act
        using var response = await SendAsync(
            new HttpMethod(method),
            "Me",
            "source-a",
            SubjectRequestBody(method),
            cancellationToken);

        // Assert
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
        Assert.True(method == "DELETE" || response.Content.Headers.ContentLocation == expected);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Fact]
    public async Task DeleteMe_BoundSubject_RemovesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (expected, _) = await CreateBoundSubjectAsync(false, cancellationToken);

        // Act
        using var deleted = await SendAsync(HttpMethod.Delete, "Me", "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var removed = await SendAsync(
            HttpMethod.Get,
            expected.AbsolutePath["/scim/v2/".Length..],
            "source-a",
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
    }

    private static string? SubjectRequestBody(
        string method
    ) => method switch
    {
        "PUT" => SubjectUser,
        "PATCH" => SubjectPatch,
        _ => null,
    };

    private async Task<(Uri Expected, EntityTagHeaderValue Tag)> CreateBoundSubjectAsync(
        bool minimalPatch,
        CancellationToken cancellationToken
    )
    {
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.SubjectKey = "stable-subject";
        App.Services.GetRequiredService<Access>()
            .NoContent = minimalPatch;

        using var created = await SendAsync(HttpMethod.Post, "Me", "source-a", SubjectUser, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var body = await ReadAsync(created, cancellationToken);
        binding.Id = Assert.IsType<string>(
            body
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        return (new Uri("https://test.example/scim/v2/Users/" + binding.Id),
            Assert.IsType<EntityTagHeaderValue>(created.Headers.ETag, exactMatch: false));
    }

    private async Task<HttpResponseMessage> ReadMeIfNoneMatchAsync(
        string method,
        string actor,
        EntityTagHeaderValue tag,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri("Me", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.IfNoneMatch.Add(tag);

        return await Client.SendAsync(request, cancellationToken);
    }

    private sealed class RedirectGrantAuthority : IScimDeviceGrantAuthority
    {
        public bool CanManage(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            string targetActor,
            bool actingAsCreator,
            ScimDeviceDelegatedOperations newRights,
            string reason,
            string policyGeneration
        ) => actingAsCreator;
    }
}
