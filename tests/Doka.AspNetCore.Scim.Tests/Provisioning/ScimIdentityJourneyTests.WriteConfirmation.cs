namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string ConfirmationActor = "cache-no-store";

    // WHY: A retry is only meaningful after the original write, so the commit and its retry form one Act.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchRetry_SameWrite_ConfirmsTheCommittedWrite(
        bool selected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, readVersion) = await CreateTaggedBadgeAsync(cancellationToken);

        // Act
        using var first = await SubmitTagsPatchAsync(target, readVersion, selected, cancellationToken);
        using var retry = await SubmitTagsPatchAsync(target, readVersion, selected, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        await AssertTagsCommittedOnceAsync(target, first.Headers.ETag, cancellationToken);
    }

    private async Task<(string Target, EntityTagHeaderValue ReadVersion)> CreateTaggedBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        var access = App.Services.GetRequiredService<Access>();
        access.LogicalWrite = new ScimLogicalWriteIdentity("tags-change", "caller", "grant");
        using var created = await SendAsync(
            HttpMethod.Post,
            BadgeCollection,
            ConfirmationActor,
            """{"schemas":["urn:example:badge"],"tags":["a","z"]}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var document = await ReadAsync(created, cancellationToken);
        var target = BadgeCollection
            + "/"
            + document
                .RootElement
                .GetProperty("id")
                .GetString();

        using var read = await SendAsync(HttpMethod.Get, target, ConfirmationActor, cancellationToken);

        return (target, Assert.IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false));
    }

    private async Task<HttpResponseMessage> SubmitTagsPatchAsync(
        string target,
        EntityTagHeaderValue readVersion,
        bool selected,
        CancellationToken cancellationToken
    )
    {
        var body = selected
            ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"tags[value eq \"a\"]","value":"b"}]}"""
            : """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"tags","value":["b","z"]}]}""";

        using var request = new HttpRequestMessage(HttpMethod.Patch, new Uri(target, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ConfirmationActor);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.IfMatch.Add(readVersion);
        request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");

        return await Client.SendAsync(request, cancellationToken);
    }

    private async Task AssertTagsCommittedOnceAsync(
        string target,
        EntityTagHeaderValue? committed,
        CancellationToken cancellationToken
    )
    {
        using var current = await SendAsync(HttpMethod.Get, target, ConfirmationActor, cancellationToken);
        Assert.Equal(committed, current.Headers.ETag);
        using var state = await ReadAsync(current, cancellationToken);
        Assert.Equal(
            """["b","z"]""",
            state
                .RootElement
                .GetProperty("tags")
                .GetRawText());
    }
}
