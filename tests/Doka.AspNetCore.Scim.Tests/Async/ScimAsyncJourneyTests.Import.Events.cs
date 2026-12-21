namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task ReceiveFullFeed_BaseUserCreated_DeliversTheFullCreateEventWithTheUser(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportScenarioAsync(fromHttp, push, cancellationToken);

        // Act
        var delivery = await ReceiveImportSetsAsync(scenario, "full", cancellationToken);

        // Assert
        var set = Assert.Single(delivery.Sets);
        Assert.Equal(0, delivery.RemainingAfterAck);
        Assert.Equal("full", set.Feed);
        var created = await VerifyImportEventAsync(scenario, set);
        AssertImportEventEnvelope(scenario, created, "urn:ietf:params:scim:event:prov:create:full");
        var data = created.Event.GetProperty("data");
        Assert.False(created.Event.TryGetProperty("attributes", out _));
        Assert.Equal(
            scenario.Id,
            data
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "public-user",
            data
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task ReceiveNoticeFeed_BaseUserCreated_DeliversACreateNoticeNamingTheUserName(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportScenarioAsync(fromHttp, push, cancellationToken);
        await ReceiveImportSetsAsync(scenario, "full", cancellationToken);

        // Act
        var delivery = await ReceiveImportSetsAsync(scenario, "notice", cancellationToken);

        // Assert
        var set = Assert.Single(delivery.Sets);
        Assert.Equal(0, delivery.RemainingAfterAck);
        Assert.Equal("notice", set.Feed);
        var notice = await VerifyImportEventAsync(scenario, set);
        AssertImportEventEnvelope(scenario, notice, "urn:ietf:params:scim:event:prov:create:notice");
        AssertNoticeAttributes(notice, "userName");
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task GetUser_NamedByTheCreateNotice_ReturnsTheUserOnlyToItsSource(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportScenarioAsync(fromHttp, push, cancellationToken);
        await ReceiveImportSetsAsync(scenario, "full", cancellationToken);
        var notice = await VerifyImportEventAsync(
            scenario,
            (await ReceiveImportSetsAsync(scenario, "notice", cancellationToken)).Sets.Single());

        var subject = ImportEventSubject(notice)
            .TrimStart('/');

        // Act
        using var response = await SendAsync(HttpMethod.Get, subject, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var current = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            scenario.Id,
            current
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "public-user",
            current
                .GetProperty("userName")
                .GetString());

        using var foreign = await SendAsync(
            HttpMethod.Get,
            subject,
            new AsyncSend { Actor = "other-source" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task GetServiceProviderConfig_AfterEveryImportJourneyWrite_AdvertisesExactlyTheObservedEvents(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        await RunEveryImportWriteAsync(scenario, cancellationToken);

        // Act
        var catalog = await ReadImportCatalogAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "request",
            catalog
                .GetProperty("securityEvents")
                .GetProperty("asyncRequest")
                .GetString());

        Assert.True(scenario.Advertised.SetEquals(scenario.Observed));
        Assert.True(scenario.Advertised.SetEquals(EventUris(catalog)));
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task GetServiceProviderConfig_FullFeedDisabled_AdvertisesEverythingButTheFullEvents(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        scenario.Subscriptions.DisableFull();

        // Act
        var catalog = await ReadImportCatalogAsync(cancellationToken);

        // Assert
        Assert.True(
            EventUris(catalog)
                .SetEquals(scenario.Advertised.Where(uri => !uri.EndsWith(":full", StringComparison.Ordinal))));
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task PollFullFeed_AfterTheFullFeedWasDisabled_KeepsOnlyTheEventPendingBeforeTheSwitch(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        var pendingFull = await SwitchToNoticeOnlyAsync(scenario, cancellationToken);

        // Act
        var retained = await PollImportFeedAsync("full", null, cancellationToken);

        // Assert
        Assert.Equal(pendingFull, Assert.Single(retained));
        Assert.Empty(await PollImportFeedAsync("full", pendingFull.Id, cancellationToken));
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task ReceiveNoticeFeed_AfterTheFullFeedWasDisabled_DeliversThePatchNotice(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        await SwitchToNoticeOnlyAsync(scenario, cancellationToken);
        var noticeOnly = EventUris(await ReadImportCatalogAsync(cancellationToken));

        // Act
        var delivery = await ReceiveImportSetsAsync(scenario, "notice", cancellationToken);

        // Assert
        var notice = await VerifyImportEventAsync(scenario, Assert.Single(delivery.Sets));
        Assert.Equal("urn:ietf:params:scim:event:prov:patch:notice", notice.Name);
        Assert.Contains(notice.Name, noticeOnly);
        Assert.Equal("/Users/" + scenario.Id, ImportEventSubject(notice));
    }

    private static string ImportEventSubject(
        ImportEvent importEvent
    ) => importEvent
            .Claims
            .GetProperty("sub_id")
            .GetProperty("uri")
            .GetString()
        ?? string.Empty;

    private static void AssertImportEventEnvelope(
        ImportScenario scenario,
        ImportEvent importEvent,
        string name
    )
    {
        Assert.Equal(
            importEvent.Set.Id,
            importEvent
                .Claims
                .GetProperty("jti")
                .GetString());

        Assert.Equal("/Users/" + scenario.Id, ImportEventSubject(importEvent));
        Assert.Equal(name, importEvent.Name);
    }

    private static void AssertNoticeAttributes(
        ImportEvent notice,
        string path
    )
    {
        Assert.False(notice.Event.TryGetProperty("data", out _));
        var attributes = notice
            .Event
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(name => name.GetString() ?? string.Empty)
            .ToArray();

        Assert.Contains(
            attributes,
            attribute => attribute == path || attribute == ScimIdentityResourceTypes.User.BaseSchema.Id + ":" + path);

        Assert.All(attributes, attribute => Assert.True(ScimFilterParser.TryParsePath(attribute, out _)));
    }

    /// <summary>
    /// Patches the display name once while both feeds publish and takes the pending full set and the notice, then
    /// disables the full feed and patches again; returns the full set that was pending before the switch.
    /// </summary>
    private async Task<DeliveredSet> SwitchToNoticeOnlyAsync(
        ImportScenario scenario,
        CancellationToken cancellationToken
    )
    {
        await PatchImportedNameAsync(scenario, "before-switch", cancellationToken);
        var pendingFull = (await PollImportFeedAsync("full", null, cancellationToken)).Single();
        RequireOutcome(1, (await ReceiveImportSetsAsync(scenario, "notice", cancellationToken)).Sets.Count);
        scenario.Subscriptions.DisableFull();
        await PatchImportedNameAsync(scenario, "after-switch", cancellationToken);

        return pendingFull;
    }

    private async Task PatchImportedNameAsync(
        ImportScenario scenario,
        string name,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(
            HttpMethod.Patch,
            "Users/" + scenario.Id,
            DisplayNamePatch(name),
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, response.StatusCode);
        var view = await ReadAsync(response, cancellationToken);
        RequireOutcome(
            name,
            view
                .GetProperty("displayName")
                .GetString());
    }
}
