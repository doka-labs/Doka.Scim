namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    // WHY: A retry is only meaningful after the original write, so the commit and its retry form one Act.
    [Fact]
    public async Task PatchMeRetry_SameSubjectAndRoute_ReissuesTheBodylessResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, originalVersion) = await CreateConfirmedSubjectAsync(cancellationToken);

        // Act
        using var changed = await PatchDisplayNameIfMatchAsync("Me", originalVersion, cancellationToken);
        using var confirmed = await PatchDisplayNameIfMatchAsync("Me", originalVersion, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.Equal(changed.Headers.ETag, confirmed.Headers.ETag);
        Assert.Empty(await confirmed.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    // WHY: A retry is only meaningful after the original write, so the commit, the subject change and the retry form
    // one Act.
    [Fact]
    public async Task PatchMeRetry_OtherBoundSubject_ReturnsPreconditionFailed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (alias, originalVersion) = await CreateConfirmedSubjectAsync(cancellationToken);

        // Act
        using var changed = await PatchDisplayNameIfMatchAsync("Me", originalVersion, cancellationToken);
        alias.SubjectKey = "subject-two";
        using var otherSubject = await PatchDisplayNameIfMatchAsync("Me", originalVersion, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, otherSubject.StatusCode);
    }

    // WHY: A retry is only meaningful after the original write, so the commit and its retry form one Act.
    [Fact]
    public async Task PatchRetry_ResourceRouteInsteadOfMe_ReturnsPreconditionFailed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (alias, originalVersion) = await CreateConfirmedSubjectAsync(cancellationToken);

        // Act
        using var changed = await PatchDisplayNameIfMatchAsync("Me", originalVersion, cancellationToken);
        using var differentRoute = await PatchDisplayNameIfMatchAsync(
            "Users/" + alias.Id,
            originalVersion,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, differentRoute.StatusCode);
    }

    private async Task<(SubjectBinding Alias, EntityTagHeaderValue OriginalVersion)> CreateConfirmedSubjectAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject-confirm"}""",
            cancellationToken);

        using var document = await ReadAsync(created, cancellationToken);
        var alias = App.Services.GetRequiredService<SubjectBinding>();
        alias.Id = document
            .RootElement
            .GetProperty("id")
            .GetString();

        alias.SubjectKey = "subject-one";
        var access = App.Services.GetRequiredService<Access>();
        access.LogicalWrite = new ScimLogicalWriteIdentity("write", "client", "grant");
        access.NoContent = true;
        using var original = await SendAsync(HttpMethod.Get, "Me", "source-a", cancellationToken);

        return (alias, Assert.IsType<EntityTagHeaderValue>(original.Headers.ETag, exactMatch: false));
    }

    private async Task<HttpResponseMessage> PatchDisplayNameIfMatchAsync(
        string route,
        EntityTagHeaderValue version,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, new Uri(route, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.IfMatch.Add(version);
        request.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"current"}]}""",
            Encoding.UTF8,
            "application/scim+json");

        return await Client.SendAsync(request, cancellationToken);
    }
}
