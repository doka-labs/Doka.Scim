using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_GroupCompletion_ReleasesOnlyTheMemberInBothRelatedScopesWithoutItsIdentifiers(
        bool grantRestricts
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = await QueueRelatedMemberGroupAsync(grantRestricts, cancellationToken);

        // Act
        var jwt = await ResultAsync(group.Result, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(jwt, Authority.Issuer, Authority.Audience, _authority.Key);
        var completion = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        var member = Assert.Single(
            completion
                .GetProperty("response")
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            "Included display",
            member
                .GetProperty("display")
                .GetString());

        Assert.Equal(
            "User",
            member
                .GetProperty("type")
                .GetString());

        Assert.False(member.TryGetProperty("value", out _));
        Assert.False(member.TryGetProperty("$ref", out _));
        Assert.DoesNotContain("Excluded display", claims.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetGroup_FullReadAfterTheRestrictedCompletion_ListsBothMembers(
        bool grantRestricts
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = await QueueRelatedMemberGroupAsync(grantRestricts, cancellationToken);
        var completed = await ReadSignedCompletionAsync(group.Result, cancellationToken);

        // Act
        using var full = await SendAsync(HttpMethod.Get, GroupPath(completed), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        Assert.Equal(
            2,
            (await ReadAsync(full, cancellationToken))
            .GetProperty("members")
            .GetArrayLength());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetGroup_ReadNarrowedToTheReleasedMember_EqualsTheCompletedGroupAndVersion(
        bool grantRestricts
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = await QueueRelatedMemberGroupAsync(grantRestricts, cancellationToken);
        var completion = await ReadSignedCompletionAsync(group.Result, cancellationToken);
        group.Scopes.ComparableRead = true;

        // Act
        using var comparable = await SendAsync(HttpMethod.Get, GroupPath(completion), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, comparable.StatusCode);
        var document = completion.GetProperty("response");
        var tag = completion
            .GetProperty("version")
            .GetString();

        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(comparable.Headers.ETag, exactMatch: false)
                .ToString(),
            tag);

        Assert.Equal(
            tag,
            document
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.True(JsonElement.DeepEquals(await ReadAsync(comparable, cancellationToken), document));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetAsyncResult_AfterTheGroupWasRenamed_ReturnsTheOriginalToken(
        bool grantRestricts
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = await QueueRelatedMemberGroupAsync(grantRestricts, cancellationToken);
        var jwt = await ResultAsync(group.Result, cancellationToken);
        var completion = (await ScimSetCodec.VerifyAsync(jwt, Authority.Issuer, Authority.Audience, _authority.Key))
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        using var renamed = await SendAsync(
            HttpMethod.Patch,
            GroupPath(completion),
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"displayName","value":"Changed"}]}
            """,
            cancellationToken);

        if (!renamed.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("An arranged precondition does not hold.");
        }

        // Act
        var again = await ResultAsync(group.Result, cancellationToken);

        // Assert
        Assert.Equal(jwt, again);
    }

    private static string GroupPath(
        JsonElement completion
    ) => "Groups/"
        + completion
            .GetProperty("response")
            .GetProperty("id")
            .GetString();

    private static ScimProvisioningScope RelatedTargets(
        ScimProvisioningScope scope,
        string[] ids
    ) => new(scope.TenantId, scope.SourceId, scope.ActorId, relatedIds: ids);

    /// <summary>
    /// Creates two users, limits the completion grant and the completion feed to related targets so that only the
    /// "included" user is in both, hides member identifiers from group reads, and queues a group with both members.
    /// </summary>
    private async Task<RelatedMemberGroup> QueueRelatedMemberGroupAsync(
        bool grantRestricts,
        CancellationToken cancellationToken
    )
    {
        var excluded = await CreateRelatedMemberAsync("excluded", cancellationToken);
        var included = await CreateRelatedMemberAsync("included", cancellationToken);
        string[] both = [excluded, included];
        string[] one = [included];
        _authority.CompletionGrantScope = scope => RelatedTargets(
            scope,
            grantRestricts
                ? one
                : both);

        _authority.CompletionFeedScope = scope => RelatedTargets(
            scope,
            grantRestricts
                ? both
                : one);

        var scopes = new RelatedMemberScopes();
        _authority.GroupProvisioningScope = (scope, operation)
            => (scopes.ComparableRead && operation == ScimProvisioningOperation.Read
                ? RelatedTargets(scope, one)
                : scope).WithReadPolicy((_, path) => path is not ("members.value" or "members.$ref"));

        _authority.CanRun = true;
        var body = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimIdentitySchemas.Group.Id },
                displayName = "Original",
                members = new[]
                {
                    new
                    {
                        value = excluded,
                        type = "User",
                        display = "Excluded display",
                    },
                    new
                    {
                        value = included,
                        type = "User",
                        display = "Included display",
                    },
                },
            });

        using var queued = await SendAsync(
            HttpMethod.Post,
            "Groups",
            new AsyncSend(body) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);

        return new RelatedMemberGroup(
            "AsyncResults/"
            + queued
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            scopes);
    }

    private async Task<string> CreateRelatedMemberAsync(
        string login,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName = login,
                }),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString()
            ?? throw new InvalidOperationException("The arranged value is missing.");
    }

    private sealed record RelatedMemberGroup(
        string Result,
        RelatedMemberScopes Scopes
    );

    /// <summary>Switch that narrows group reads to the released member once the comparable read is due.</summary>
    private sealed class RelatedMemberScopes
    {
        internal bool ComparableRead { get; set; }
    }
}
