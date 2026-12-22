using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task DeliverAsync_GroupReplacedAndThenPatched_DeliversOneNoticePerWrite()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await ReplaceAndPatchNoticedGroupAsync(cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var grant = await ResolveGroupNoticeFeedAsync(cancellationToken);
        var store = di.ServiceProvider.GetRequiredService<IScimSetStore>();

        // Act
        var page = await ScimSetFeedDrain.DeliverAllAsync(store, grant.Feed, cancellationToken);

        // Assert
        Assert.Equal(2, page.Count);
    }

    [Fact]
    public async Task RecoverAsync_GroupNotices_AreAPutAndAPatchNoticeForTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = await ReplaceAndPatchNoticedGroupAsync(cancellationToken);

        // Act
        var notices = await RecoverGroupNoticesAsync(cancellationToken);

        // Assert
        Assert.Equal(
            ["urn:ietf:params:scim:event:prov:patch:notice", "urn:ietf:params:scim:event:prov:put:notice"],
            notices
                .Select(notice => notice.Name)
                .Order(StringComparer.Ordinal));

        Assert.All(notices, notice => Assert.Equal("/" + group.Target, notice.Subject));
    }

    [Fact]
    public async Task RecoverAsync_GroupNotices_NameTheChangedPathsWithoutDataOrMemberIds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = await ReplaceAndPatchNoticedGroupAsync(cancellationToken);

        // Act
        var notices = await RecoverGroupNoticesAsync(cancellationToken);

        // Assert
        Assert.All(
            notices,
            notice =>
            {
                var paths = notice
                    .Event
                    .GetProperty("attributes")
                    .EnumerateArray()
                    .Select(path => path.GetString())
                    .ToArray();

                Assert.Contains(paths, path => path is "members" or "members.value");
                Assert.Equal(
                    notice.Name == "urn:ietf:params:scim:event:prov:put:notice",
                    paths.Contains("displayName"));

                Assert.False(notice.Event.TryGetProperty("data", out _));
                Assert.All(
                    group.Members,
                    member => Assert.DoesNotContain(member, notice.Event.GetRawText(), StringComparison.Ordinal));
            });
    }

    [Fact]
    public async Task GetGroup_AfterTheReplacementAndPatchNotices_ReturnsTheReconciledGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var group = await ReplaceAndPatchNoticedGroupAsync(cancellationToken);

        // Act
        using var reconciled = await SendAsync(HttpMethod.Get, group.Target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reconciled.StatusCode);
        var document = await ReadAsync(reconciled, cancellationToken);
        Assert.Equal(
            "replaced",
            document
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            new[] { group.Members[0], group.Members[2] }.Order(StringComparer.Ordinal),
            document
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal));
    }

    private static string NoticedGroupBody(
        string name,
        string member
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.Group.Id },
            displayName = name,
            members = new[] { new { value = member } },
        });

    /// <summary>
    /// Restarts with group notices published to a feed, creates three users and a group of the first, replaces it with
    /// a group of the second, and then patches it to the first and third.
    /// </summary>
    private async Task<NoticedGroup> ReplaceAndPatchNoticedGroupAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimPublicationSubscriptions>(new GroupNotices(_authority));
                },
            },
            cancellationToken);

        List<string> ids = [];
        foreach (var name in new[] { "first", "second", "third" })
        {
            using var user = await SendAsync(HttpMethod.Post, "Users", SubjectInput(name), cancellationToken);
            RequireOutcome(HttpStatusCode.Created, user.StatusCode);
            ids.Add(
                (await ReadAsync(user, cancellationToken))
                .GetProperty("id")
                .GetString()
                ?? throw new InvalidOperationException("The arranged user has no id."));
        }

        using var created = await SendAsync(
            HttpMethod.Post,
            "Groups",
            NoticedGroupBody("before", ids[0]),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        var target = "Groups/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        using var replacement = await SendAsync(
            HttpMethod.Put,
            target,
            NoticedGroupBody("replaced", ids[1]),
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, replacement.StatusCode);
        using var patch = await SendAsync(
            HttpMethod.Patch,
            target,
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_patchSchemas,
                    Operations = new object[]
                    {
                        new
                        {
                            op = "remove",
                            path = "members[value eq " + JsonSerializer.Serialize(ids[1]) + "]",
                        },
                        new
                        {
                            op = "add",
                            path = "members",
                            value = new[] { new { value = ids[0] }, new { value = ids[2] } },
                        },
                    },
                }),
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, patch.StatusCode);
        await ProveNoticeMembersAsync(target, ids, cancellationToken);

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return new NoticedGroup(target, ids.ToArray());
    }

    /// <summary>
    /// Applies the host's order proof for the members of both group notices. The notice feed carries no user
    /// creations, so a notice that adds members waits for that proof, on poll as on push.
    /// </summary>
    private async Task ProveNoticeMembersAsync(
        string target,
        List<string> members,
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var grant = await ResolveGroupNoticeFeedAsync(cancellationToken);
        var subject = "/" + target;
        var notices = await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimSetDelivery>()
            .Where(row => EF.Property<string?>(row, "SubjectUri") == subject)
            .Select(row => EF.Property<string>(row, "Id"))
            .ToListAsync(cancellationToken);

        var pushes = di.ServiceProvider.GetRequiredService<IScimPushStore>();
        var evidence = new ScimPushOrderEvidence
        {
            EvidenceId = Guid.NewGuid(),
            Satisfied = new ScimPushPrerequisites { Resources = members.ToArray() },
        };

        var proved = 0;
        foreach (var notice in notices)
        {
            if (await pushes.ApplyOrderProofAsync(
                grant.Feed,
                notice,
                (_, _, _) => Task.FromResult<ScimPushOrderEvidence?>(evidence),
                cancellationToken))
            {
                proved++;
            }
        }

        RequireOutcome(2, proved);
    }

    private async Task<ScimSetFeedGrant> ResolveGroupNoticeFeedAsync(
        CancellationToken cancellationToken
    ) => await _authority.ResolveAsync(
            Authority.Principal("original"),
            "group-notices",
            ScimSetFeedOperation.Poll,
            cancellationToken)
        ?? throw new InvalidOperationException("The group notice feed grant is missing.");

    /// <summary>Delivers the group notice feed and recovers and verifies every delivered notice.</summary>
    private async Task<GroupNotice[]> RecoverGroupNoticesAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var actor = Authority.Principal("original");
        var grant = await ResolveGroupNoticeFeedAsync(cancellationToken);
        var store = di.ServiceProvider.GetRequiredService<IScimSetStore>();
        var service = di.ServiceProvider.GetRequiredService<ScimSetFeedService>();
        var page = await ScimSetFeedDrain.DeliverAllAsync(store, grant.Feed, cancellationToken);
        List<GroupNotice> notices = [];
        foreach (var item in page)
        {
            var signed = await service.RecoverAsync(actor, "group-notices", false, item.Id, cancellationToken)
                ?? throw new InvalidOperationException("A delivered group notice could not be recovered.");

            var claims = await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key);
            var entry = claims
                .GetProperty("events")
                .EnumerateObject()
                .Single();

            notices.Add(
                new GroupNotice(
                    entry.Name,
                    claims
                        .GetProperty("sub_id")
                        .GetProperty("uri")
                        .GetString(),
                    entry.Value));
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return notices.ToArray();
    }

    private sealed record NoticedGroup(
        string Target,
        string[] Members
    );

    private sealed record GroupNotice(
        string Name,
        string? Subject,
        JsonElement Event
    );

    private sealed class GroupNotices : IScimPublicationSubscriptions
    {
        private readonly Authority _authority;

        public GroupNotices(
            Authority authority
        )
        {
            _authority = authority;
        }

        public async Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
            ScimPublicationChange change,
            CancellationToken cancellationToken
        )
        {
            if (change.Scope.TenantId != "tenant"
                || change.Scope.SourceId != "source"
                || change.Type.Name != "Group"
                || change.Method is not ("PUT" or "PATCH"))
            {
                return [];
            }

            var grant = Assert.IsType<ScimSetFeedGrant>(
                await _authority.ResolveAsync(
                    Authority.Principal("original"),
                    "group-notices",
                    ScimSetFeedOperation.Publish,
                    cancellationToken),
                exactMatch: false);

            return
            [
                new ScimPublicationTarget(
                    grant with
                    {
                        PublisherCredentials = new SigningCredentials(
                            _authority.Key,
                            SecurityAlgorithms.EcdsaSha256),
                    },
                    "group-updates",
                    _ => true,
                    (_, _) => true,
                    _ => true),
            ];
        }
    }
}
