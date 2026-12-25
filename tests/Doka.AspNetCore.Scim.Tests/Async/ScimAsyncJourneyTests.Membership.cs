using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string SiteTagsSchema = "urn:example:site:tags";

    private const string ForwardSelectorBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
          {"method":"PATCH","path":"/Groups/bulkId:g",
          "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"remove","path":"members[$ref eq \"bulkId:u\"]"}]}},
          {"method":"POST","path":"/Groups","bulkId":"g",
          "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],
            "displayName":"Team","members":[{"value":"bulkId:u","$ref":"bulkId:u"},{"value":"bulkId:k",
            "$ref":"bulkId:k"}]}},
          {"method":"POST","path":"/Users","bulkId":"u",
          "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"removed"}},
          {"method":"POST","path":"/Users","bulkId":"k",
          "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"retained"}}]}
        """;

    private static readonly ScimResourceTypeDefinition s_workerSite = new(
        "Site",
        "/Sites",
        ScimIdentitySchemas.Group,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    "urn:example:site:tags",
                    "Tags",
                    [new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true)]),
                false),
        ]);

    private static readonly ScimResourceCatalog s_membershipCatalog = new(
        [s_workerSite, new ScimResourceTypeDefinition("Group", "/nested/Teams", ScimIdentitySchemas.Group)]);

    [Fact]
    public async Task GetBulkChild_SitePatchResumedWithEveryFieldGranted_Completes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueSiteRenameAndRestartAsync(null, cancellationToken);

        // Act
        var signed = await ResultAsync("AsyncResults/" + queued.Transaction + "/0", cancellationToken);

        // Assert
        var claims = ScimSetCodec.Verify(signed, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            ScimSecurityEvents.BulkTransaction(queued.Transaction, 0),
            claims
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            "200",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData("displayName")]
    [InlineData("tags")]
    public async Task GetBulkChild_SitePatchResumedAfterAFieldWasRevoked_CompletesWith403(
        string? revokedField
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueSiteRenameAndRestartAsync(revokedField, cancellationToken);

        // Act
        var signed = await ResultAsync("AsyncResults/" + queued.Transaction + "/0", cancellationToken);

        // Assert
        var claims = ScimSetCodec.Verify(signed, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            ScimSecurityEvents.BulkTransaction(queued.Transaction, 0),
            claims
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            "403",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData("displayName", "Office", "old")]
    [InlineData("tags", "Office", "old")]
    [InlineData(null, "Branch", "new")]
    public async Task GetSite_AfterTheResumedSitePatch_HasEitherEveryChangeOrNone(
        string? revokedField,
        string displayName,
        string tag
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueSiteRenameAndRestartAsync(revokedField, cancellationToken);
        await ResultAsync("AsyncResults/" + queued.Transaction + "/0", cancellationToken);

        // Act
        using var read = await SendAsync(HttpMethod.Get, "/membership-worker/Sites/" + queued.Id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var stored = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            displayName,
            stored
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            tag,
            Assert
                .Single(
                    stored
                        .GetProperty(SiteTagsSchema)
                        .GetProperty("tags")
                        .EnumerateArray())
                .GetString());
    }

    [Theory]
    [InlineData("displayName", 1)]
    [InlineData("tags", 1)]
    [InlineData(null, 2)]
    public async Task GetBulkChild_ResumedSitePatch_AdvancesTheRevisionAndJournalOnlyWhenItCommits(
        string? revokedField,
        int revision
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueSiteRenameAndRestartAsync(revokedField, cancellationToken);

        // Act
        await ResultAsync("AsyncResults/" + queued.Transaction + "/0", cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            revision,
            await db
                .Set<ScimResourceRecord>()
                .Where(row => row.Id == queued.Id)
                .Select(row => row.Revision)
                .SingleAsync(cancellationToken));

        Assert.Equal(
            revision,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.ResourceId == queued.Id, cancellationToken));
    }

    [Fact]
    public async Task GetAsyncResult_SiteWithANestedTeamMember_Completes201WithoutMeta()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueSiteWithNestedTeamAsync(cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(queued.Route, cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.False(
            completion
                .GetProperty("response")
                .TryGetProperty("meta", out _));
    }

    [Fact]
    public async Task GetSite_CompletedWithANestedTeamMember_KeepsTheRegisteredMemberReference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueSiteWithNestedTeamAsync(cancellationToken);
        var claims = ScimSetCodec.Verify(
            await ResultAsync(queued.Route, cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        var subject = claims
            .GetProperty("sub_id")
            .GetProperty("uri")
            .GetString();

        // Act
        using var result = await SendAsync(HttpMethod.Get, "/membership-worker" + subject, cancellationToken);

        // Assert
        Assert.NotNull(result.Headers.ETag);
        var document = await ReadAsync(result, cancellationToken);
        Assert.False(document.TryGetProperty("meta", out _));
        Assert.Equal(
            "nested/Teams/" + queued.Member,
            document
                .GetProperty("members")[0]
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [InlineData(false, 0, "200")]
    [InlineData(false, 1, "201")]
    [InlineData(false, 2, "201")]
    [InlineData(false, 3, "201")]
    [InlineData(true, 0, "403")]
    [InlineData(true, 1, "201")]
    [InlineData(true, 2, "201")]
    [InlineData(true, 3, "201")]
    public async Task GetBulkChild_ForwardMemberReferenceInAPatchSelector_CompletesEachPartUnderItsIndex(
        bool revokeSelectorRead,
        int index,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var transaction = await QueueForwardSelectorBulkAsync(revokeSelectorRead, cancellationToken);

        // Act
        var claims = await ReadForwardSelectorCompletionsAsync(transaction, cancellationToken);

        // Assert
        Assert.Equal(
            ScimSecurityEvents.BulkTransaction(transaction, index),
            claims[index]
                .GetProperty("txn")
                .GetString());

        Assert.Equal(
            status,
            claims[index]
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBulkChild_ForwardMemberReferenceInAPatchSelector_ResolvesEachReferenceToItsCreatedSubject(
        bool revokeSelectorRead
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var transaction = await QueueForwardSelectorBulkAsync(revokeSelectorRead, cancellationToken);

        // Act
        var claims = await ReadForwardSelectorCompletionsAsync(transaction, cancellationToken);

        // Assert
        var subjects = claims
            .Select(claim => Assert.IsType<string>(
                claim
                    .GetProperty("sub_id")
                    .GetProperty("uri")
                    .GetString(),
                exactMatch: false))
            .ToArray();

        Assert.Equal(subjects[1], subjects[0]);
        Assert.NotEqual(subjects[2], subjects[3]);
        var createdMembers = claims[1]
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("response")
            .GetProperty("members")
            .EnumerateArray()
            .Select(entry => entry
                .GetProperty("value")
                .GetString())
            .ToArray();

        Assert.Equal(2, createdMembers.Length);
        Assert.Contains(
            subjects[2]
                .Split('/')[^1],
            createdMembers);

        Assert.Contains(
            subjects[3]
                .Split('/')[^1],
            createdMembers);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task GetGroup_AfterTheForwardSelectorPatch_RemovesTheSelectedMemberOnlyWhenTheSelectorWasReadable(
        bool revokeSelectorRead,
        int members
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var transaction = await QueueForwardSelectorBulkAsync(revokeSelectorRead, cancellationToken);
        var subjects = (await ReadForwardSelectorCompletionsAsync(transaction, cancellationToken))
            .Select(claim => Assert
                .IsType<string>(
                    claim
                        .GetProperty("sub_id")
                        .GetProperty("uri")
                        .GetString(),
                    exactMatch: false)
                .Split('/')[^1])
            .ToArray();

        // Act
        using var result = await SendAsync(HttpMethod.Get, "Groups/" + subjects[1], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var remaining = (await ReadAsync(result, cancellationToken))
            .GetProperty("members")
            .EnumerateArray()
            .Select(member => member
                .GetProperty("value")
                .GetString())
            .ToArray();

        Assert.Equal(members, remaining.Length);

        Assert.Contains(subjects[3], remaining);
        Assert.Equal(revokeSelectorRead, remaining.Contains(subjects[2]));
    }

    private async Task<string> CreateTaggedSiteAsync(
        string tags,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/membership-worker/Sites",
            $$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group","urn:example:site:tags"],
             "displayName":"Office","urn:example:site:tags":{"tags":{{{tags}}}}}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return "/Sites/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();
    }

    /// <summary>
    /// Queues a bulk patch that changes the tags and the display name of a site, then restarts with the given field
    /// write grant revoked.
    /// </summary>
    private async Task<QueuedSiteRename> QueueSiteRenameAndRestartAsync(
        string? revokedField,
        CancellationToken cancellationToken
    )
    {
        var target = await CreateTaggedSiteAsync("""["old"]""", cancellationToken);
        using var queued = await SendAsync(
            HttpMethod.Post,
            "/membership-worker/Bulk",
            new AsyncSend(
                $$$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                 {"method":"PATCH","path":"{{{target}}}","data":{
                  "schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                   {"op":"replace","path":"urn:example:site:tags:tags","value":["new"]},
                   {"op":"replace","path":"displayName","value":"Branch"}]}}]}
                """) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);
        var transaction = queued
            .Headers
            .GetValues("Set-Txn")
            .Single();

        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.DeniedWriteField = revokedField;
        _authority.CanRun = true;
        await StartAsync(cancellationToken);

        return new QueuedSiteRename(target["/Sites/".Length..], transaction);
    }

    private async Task<QueuedNestedTeamSite> QueueSiteWithNestedTeamAsync(
        CancellationToken cancellationToken
    )
    {
        const string schema = "urn:ietf:params:scim:schemas:core:2.0:Group";
        using var created = await SendAsync(
            HttpMethod.Post,
            "/membership-worker/nested/Teams",
            $$"""{"schemas":["{{schema}}"],"displayName":"Team"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        var member = (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        using var queued = await SendAsync(
            HttpMethod.Post,
            "/membership-worker/Sites",
            new AsyncSend(
                $$"""{"schemas":["{{schema}}"],"displayName":"Office","members":["""
                + $$"""{"type":"Group","$ref":"nested/Teams/{{member}}"}]}""") { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);
        _authority.CanRun = true;

        return new QueuedNestedTeamSite(
            member,
            "AsyncResults/"
            + queued
                .Headers
                .GetValues("Set-Txn")
                .Single());
    }

    private async Task<string> QueueForwardSelectorBulkAsync(
        bool revokeSelectorRead,
        CancellationToken cancellationToken
    )
    {
        using var queued = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(ForwardSelectorBulk) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);
        _authority.DenyPatchMemberReferenceRead = revokeSelectorRead;
        _authority.CanRun = true;

        return queued
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }

    private async Task<JsonElement[]> ReadForwardSelectorCompletionsAsync(
        string transaction,
        CancellationToken cancellationToken
    )
    {
        var claims = new JsonElement[4];
        for (var index = 0; index < claims.Length; index++)
        {
            var jwt = await ResultAsync(
                FormattableString.Invariant($"AsyncResults/{transaction}/{index}"),
                cancellationToken);

            claims[index] = ScimSetCodec.Verify(jwt, Authority.Issuer, Authority.Audience, _authority.Key);
        }

        return claims;
    }

    private sealed record QueuedSiteRename(
        string? Id,
        string Transaction
    );

    private sealed record QueuedNestedTeamSite(
        string? Member,
        string Route
    );
}
