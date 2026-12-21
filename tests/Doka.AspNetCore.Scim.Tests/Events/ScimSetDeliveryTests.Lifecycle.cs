namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string ProvisioningPrefix = "urn:ietf:params:scim:event:prov:";

    private const string DeactivatePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"active",
        "value":false}]}
        """;

    [Fact]
    public async Task Patch_ActiveChangesOfAUserOnACoupledFeed_PublishesOneSignedTransitionPerDirection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.CoupleCombinedActive = true;
        var id = await ArrangeActiveMemberAsync(host, cancellationToken);

        // Act
        await PatchActiveAsync(host, id, """{"op":"replace","path":"Active","value":false}""", cancellationToken);
        await PatchActiveAsync(host, id, """{"op":"remove","path":"ACTIVE"}""", cancellationToken);
        var published = await ReadPublishedClaimsAsync(host, "combined", cancellationToken);

        // Assert
        Assert.All(published, claims => Assert.Equal("/Users/" + id, SubjectUri(claims)));
        var events = published
            .Select(claims => Assert.Single(
                    claims
                        .GetProperty("events")
                        .EnumerateObject())
                .Name)
            .ToList();

        Assert.Equal(1, events.Count(name => name == ProvisioningPrefix + "activate"));
        Assert.Equal(1, events.Count(name => name == ProvisioningPrefix + "deactivate"));
        Assert.Equal(
            1,
            events.Count(name => name.StartsWith(ProvisioningPrefix + "create:", StringComparison.Ordinal)));

        Assert.Equal(2, events.Count(name => name.StartsWith(ProvisioningPrefix + "patch:", StringComparison.Ordinal)));

        Assert.Equal(5, events.Count);
    }

    [Fact]
    public async Task Patch_ActiveChangesOfAUserOnAFeedWithoutCoupling_PublishesNoTransition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.CoupleCombinedActive = true;
        var id = await ArrangeActiveMemberAsync(host, cancellationToken);

        // Act
        await PatchActiveAsync(host, id, """{"op":"replace","path":"Active","value":false}""", cancellationToken);
        await PatchActiveAsync(host, id, """{"op":"remove","path":"ACTIVE"}""", cancellationToken);
        var published = await ReadPublishedClaimsAsync(host, "full-only", cancellationToken);

        // Assert
        Assert.All(published, claims => Assert.Equal("/Users/" + id, SubjectUri(claims)));
        var events = published
            .Select(claims => Assert.Single(
                    claims
                        .GetProperty("events")
                        .EnumerateObject())
                .Name)
            .ToList();

        Assert.Equal(0, events.Count(name => name == ProvisioningPrefix + "activate"));
        Assert.Equal(0, events.Count(name => name == ProvisioningPrefix + "deactivate"));
        Assert.Equal(
            1,
            events.Count(name => name.StartsWith(ProvisioningPrefix + "create:", StringComparison.Ordinal)));

        Assert.Equal(2, events.Count(name => name.StartsWith(ProvisioningPrefix + "patch:", StringComparison.Ordinal)));

        Assert.Equal(3, events.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_VisibleAttributeUnderAConfirmedLifecycle_LeavesThreeEventsOnTheCombinedFeed(
        bool separateContext
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Publish, cancellationToken)).Feed;
        await ArrangeTargetAccountAsync(host, separateContext, cancellationToken);
        var id = await CreateReadyUserAsync(host, cancellationToken);

        // Act
        await PatchDisplayNameAsync(host, id, cancellationToken);
        var delivered = await host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);

        // Assert
        Assert.Equal(3, delivered.Items.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_ActiveChangeReusingTheConfirmedEffectRevision_Throws409AndRollsBackTargetAndResource(
        bool separateContext
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.User;
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Publish, cancellationToken)).Feed;
        var target = await ArrangeTargetAccountAsync(host, separateContext, cancellationToken);
        var id = await CreateReadyUserAsync(host, cancellationToken);
        var changed = await PatchDisplayNameAsync(host, id, cancellationToken);
        await host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        target.Confirmed = new ScimConfirmedLifecycle(false, "target-17");
        var changeStatus = UserPatch(DeactivatePatch);

        // Act
        var error = await Record.ExceptionAsync(() => host.Resources.PatchAsync(
            s_source,
            type,
            id,
            changeStatus,
            null,
            cancellationToken));

        var active = await ReadTargetActiveAsync(host, cancellationToken);
        var current = await host.Resources.GetAsync(s_source, type, id, cancellationToken);

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.True(active);
        Assert.Equal(
            changed.Revision,
            Assert.IsType<ScimResourceSnapshot>(current, exactMatch: false)
                .Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_ActiveChangeWithANewConfirmedEffectRevision_AppliesTheTargetAndPublishesTwoMoreEvents(
        bool separateContext
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.User;
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Publish, cancellationToken)).Feed;
        var target = await ArrangeTargetAccountAsync(host, separateContext, cancellationToken);
        var id = await CreateReadyUserAsync(host, cancellationToken);
        await PatchDisplayNameAsync(host, id, cancellationToken);
        await host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        target.Confirmed = new ScimConfirmedLifecycle(false, "target-17");
        var changeStatus = UserPatch(DeactivatePatch);
        await ArrangeRefusalAsync(
            () => host.Resources.PatchAsync(s_source, type, id, changeStatus, null, cancellationToken),
            409);

        target.Confirmed = new ScimConfirmedLifecycle(false, "target-18");

        // Act
        await host.Resources.PatchAsync(s_source, type, id, changeStatus, null, cancellationToken);
        var active = await ReadTargetActiveAsync(host, cancellationToken);
        var delivered = await host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);

        // Assert
        Assert.False(active);
        Assert.Equal(5, delivered.Items.Count);
    }

    private static async Task<string> ArrangeActiveMemberAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.Resources.CreateAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            UserInput(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member","ACTIVE":true}
                """),
            cancellationToken);

        return ResourceId(created.Resource);
    }

    private static Task<ScimResourceSnapshot> PatchActiveAsync(
        SetHost host,
        string id,
        string operation,
        CancellationToken cancellationToken
    )
    {
        var request =
            $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operation}}]}""";

        return host.Resources.PatchAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            id,
            UserPatch(request),
            null,
            cancellationToken);
    }

    private static async Task<List<JsonElement>> ReadPublishedClaimsAsync(
        SetHost host,
        string feedId,
        CancellationToken cancellationToken
    )
    {
        var grant = await host.GrantAsync(feedId, ScimSetFeedOperation.Poll, cancellationToken);
        List<JsonElement> published = [];
        foreach (var item in (await host.Sets.DeliverAsync(
            grant.Feed,
            10,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken)).Items)
        {
            var original = await host.OriginalAsync(feedId, item.Id, cancellationToken);
            published.Add(await ClaimsAsync(original, grant.VerificationKey));
        }

        return published;
    }

    private static async Task<TargetAccount> ArrangeTargetAccountAsync(
        SetHost host,
        bool separateContext,
        CancellationToken cancellationToken
    )
    {
        await host.Db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE TargetAccount (Id INTEGER PRIMARY KEY, Active INTEGER NOT NULL, Revision TEXT NOT NULL)",
            cancellationToken);

        var target = new TargetAccount(separateContext);
        host.Authority.ApplyLifecycle = target.ApplyAsync;

        return target;
    }

    private static async Task<string> CreateReadyUserAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.Resources.CreateAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            UserInput(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ready"}
                """),
            cancellationToken);

        return ResourceId(created.Resource);
    }

    private static Task<ScimResourceSnapshot> PatchDisplayNameAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    ) => host.Resources.PatchAsync(
        s_source,
        ScimIdentityResourceTypes.User,
        id,
        UserPatch(
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
            "path":"displayName","value":"Visible"}]}
            """),
        null,
        cancellationToken);

    private static Task<bool> ReadTargetActiveAsync(
        SetHost host,
        CancellationToken cancellationToken
    ) => host
        .Db
        .Database
        .SqlQueryRaw<bool>("SELECT Active AS Value FROM TargetAccount WHERE Id=1")
        .SingleAsync(cancellationToken);

    private sealed class TargetAccount
    {
        private readonly bool _separateContext;

        public TargetAccount(
            bool separateContext
        )
        {
            _separateContext = separateContext;
        }

        internal ScimConfirmedLifecycle Confirmed { get; set; } = new(true, "target-17");

        internal async Task<ScimConfirmedLifecycle> ApplyAsync(
            Host host,
            CancellationToken cancellationToken
        )
        {
            await using var joined = _separateContext
                ? new DbContext(
                    new DbContextOptionsBuilder().UseSqlite(host.Database.GetDbConnection())
                        .Options)
                : null;

            if (joined is not null)
            {
                await joined.Database.UseTransactionAsync(
                    Assert
                        .IsType<IDbContextTransaction>(host.Database.CurrentTransaction, exactMatch: false)
                        .GetDbTransaction(),
                    cancellationToken);
            }

            var database = (joined ?? host).Database;
            var target = Confirmed;
            await database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO TargetAccount VALUES(1,{target.Active},{target.EffectRevision})
                ON CONFLICT(Id) DO UPDATE SET Active=excluded.Active,Revision=excluded.Revision
                """,
                cancellationToken);

            return new ScimConfirmedLifecycle(
                await database
                    .SqlQueryRaw<bool>("SELECT Active AS Value FROM TargetAccount WHERE Id=1")
                    .SingleAsync(cancellationToken),
                await database
                    .SqlQueryRaw<string>("SELECT Revision AS Value FROM TargetAccount WHERE Id=1")
                    .SingleAsync(cancellationToken));
        }
    }
}
