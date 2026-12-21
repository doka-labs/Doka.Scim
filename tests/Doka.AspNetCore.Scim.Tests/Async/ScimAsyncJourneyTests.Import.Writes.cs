using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly (string Value, bool Deferred, bool Bulk)[] s_importWrites =
    [
        ("normal-change", false, false),
        ("batch-change", false, true),
        ("single-change", true, false),
        ("bulk-change", true, true),
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, bool, int> ImportWrites { get; } = new(
        ImportCaseRows()
            .SelectMany(row => Enumerable
                .Range(0, s_importWrites.Length)
                .Select(write => (row.FromHttp, row.Push, write))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<bool, bool, int> DeferredImportWrites { get; } = new(
        ImportCaseRows()
            .SelectMany(row => new[] { 2, 3 }.Select(write => (row.FromHttp, row.Push, write))));

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task PatchUser_ImportedUserWithItsValidator_Returns200WithTheChangeUnderANewValidator(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;

        // Act
        using var response = await SendImportWriteAsync(scenario, 0, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resource = await ReadAsync(response, cancellationToken);
        AssertImportedChange(scenario, resource, "normal-change");
        Assert.NotNull(response.Headers.ETag);
        Assert.NotEqual(scenario.PriorTag, response.Headers.ETag);
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task PatchUser_ImportedUserWithTheValidatorBeforeTheChange_Returns412(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;
        using var changed = await SendImportWriteAsync(scenario, 0, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, changed.StatusCode);

        // Act
        using var stale = await SendAsync(
            HttpMethod.Patch,
            "Users/" + scenario.Id,
            new AsyncSend(DisplayNamePatch("stale-change")) { Condition = scenario.PriorTag.ToString() },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        var error = await ReadAsync(stale, cancellationToken);
        Assert.Equal(
            "412",
            error
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task PostBulk_PatchOfTheImportedUser_Returns200WithThePart(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;

        // Act
        using var response = await SendImportWriteAsync(scenario, 1, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var envelope = await ReadAsync(response, cancellationToken);
        var item = Assert.Single(BulkParts(envelope));
        Assert.Equal("200", PartStatus(item));
        AssertImportedChange(scenario, item.GetProperty("response"), "batch-change");
    }

    [Theory]
    [MemberData(nameof(DeferredImportWrites))]
    public async Task GetAsyncResult_DeferredPatchOfTheImportedUserForAnotherSource_Returns404(
        bool fromHttp,
        bool push,
        int write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;
        var route = await AcceptDeferredImportWriteAsync(scenario, write, cancellationToken);

        // Act
        using var unauthorized = await SendAsync(
            HttpMethod.Get,
            route,
            new AsyncSend { Actor = "other-source" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unauthorized.StatusCode);
        var error = await ReadAsync(unauthorized, cancellationToken);
        Assert.Equal(
            "404",
            error
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ImportCases))]
    public async Task GetBulkDirectory_DeferredPatchOfTheImportedUser_ListsThePart(
        bool fromHttp,
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;
        using var response = await SendImportWriteAsync(scenario, 3, cancellationToken);
        RequireOutcome(HttpStatusCode.Accepted, response.StatusCode);
        var transaction = response
            .Headers
            .GetValues("Set-Txn")
            .Single();

        // Act
        using var directory = await SendAsync(HttpMethod.Get, "AsyncResults/" + transaction, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, directory.StatusCode);
        var links = await ReadAsync(directory, cancellationToken);
        Assert.Single(ScimCompletionDirectory.Read(links, DirectoryOf(response), transaction));
    }

    [Theory]
    [MemberData(nameof(DeferredImportWrites))]
    public async Task GetAsyncResult_DeferredPatchOfTheImportedUser_Completes200WithTheChange(
        bool fromHttp,
        bool push,
        int write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;
        var route = await AcceptDeferredImportWriteAsync(scenario, write, cancellationToken);

        // Act
        var compact = await ResultAsync(route, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(compact, Authority.Issuer, Authority.Audience, _authority.Key);
        var completion = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        AssertImportedChange(scenario, completion.GetProperty("response"), s_importWrites[write].Value);
    }

    [Theory]
    [MemberData(nameof(DeferredImportWrites))]
    public async Task ReceiveCompletionsFeed_AfterTheDeferredPatch_DeliversTheSameCompletion(
        bool fromHttp,
        bool push,
        int write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;
        var route = await AcceptDeferredImportWriteAsync(scenario, write, cancellationToken);
        var compact = await ResultAsync(route, cancellationToken);

        // Act
        var delivery = await ReceiveImportSetsAsync(scenario, "completions", cancellationToken);

        // Assert
        Assert.Equal(
            compact,
            Assert.Single(delivery.Sets)
                .Token);
    }

    [Theory]
    [MemberData(nameof(ImportWrites))]
    public async Task ReceiveFullFeed_AfterAPatchOfTheImportedUser_DeliversTheFullPatchEvent(
        bool fromHttp,
        bool push,
        int write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;
        await CompleteImportWriteAsync(scenario, write, cancellationToken);

        // Act
        var delivery = await ReceiveImportSetsAsync(scenario, "full", cancellationToken);

        // Assert
        var set = Assert.Single(delivery.Sets);
        Assert.Equal(0, delivery.RemainingAfterAck);
        Assert.Equal("full", set.Feed);
        var patched = await VerifyImportEventAsync(scenario, set);
        AssertImportEventEnvelope(scenario, patched, "urn:ietf:params:scim:event:prov:patch:full");
        var operation = Assert.Single(
            patched
                .Event
                .GetProperty("data")
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "displayName",
            operation
                .GetProperty("path")
                .GetString());

        Assert.Equal(
            s_importWrites[write].Value,
            operation
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(ImportWrites))]
    public async Task ReceiveNoticeFeed_AfterAPatchOfTheImportedUser_DeliversAPatchNoticeNamingTheDisplayName(
        bool fromHttp,
        bool push,
        int write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await StartImportDayTwoAsync(fromHttp, push, cancellationToken);
        _authority.CanRun = true;
        await CompleteImportWriteAsync(scenario, write, cancellationToken);
        await ReceiveImportSetsAsync(scenario, "full", cancellationToken);

        // Act
        var delivery = await ReceiveImportSetsAsync(scenario, "notice", cancellationToken);

        // Assert
        var set = Assert.Single(delivery.Sets);
        Assert.Equal(0, delivery.RemainingAfterAck);
        Assert.Equal("notice", set.Feed);
        var notice = await VerifyImportEventAsync(scenario, set);
        AssertImportEventEnvelope(scenario, notice, "urn:ietf:params:scim:event:prov:patch:notice");
        AssertNoticeAttributes(notice, "displayName");
        using var response = await SendAsync(
            HttpMethod.Get,
            ImportEventSubject(notice)
                .TrimStart('/'),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var current = await ReadAsync(response, cancellationToken);
        AssertImportedChange(scenario, current, s_importWrites[write].Value);
        using var foreign = await SendAsync(
            HttpMethod.Get,
            ImportEventSubject(notice)
                .TrimStart('/'),
            new AsyncSend { Actor = "other-source" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    private static void AssertImportedChange(
        ImportScenario scenario,
        JsonElement resource,
        string value
    )
    {
        Assert.Equal(
            value,
            resource
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            scenario.Id,
            resource
                .GetProperty("id")
                .GetString());
    }

    /// <summary>
    /// Sends the display-name patch of the given kind: direct with the prior validator, bulk, deferred, or deferred
    /// bulk.
    /// </summary>
    private Task<HttpResponseMessage> SendImportWriteAsync(
        ImportScenario scenario,
        int write,
        CancellationToken cancellationToken
    )
    {
        var (value, deferred, bulk) = s_importWrites[write];
        var target = "Users/" + scenario.Id;
        var payload = bulk
            ? JsonSerializer.Serialize(
                new
                {
                    schemas = s_bulkSchema,
                    Operations = new[]
                    {
                        new
                        {
                            method = "PATCH",
                            path = "/" + target,
                            data = JsonSerializer.Deserialize<JsonElement>(DisplayNamePatch(value)),
                        },
                    },
                })
            : DisplayNamePatch(value);

        return SendAsync(
            bulk
                ? HttpMethod.Post
                : HttpMethod.Patch,
            bulk
                ? "Bulk"
                : target,
            new AsyncSend(payload)
            {
                Async = deferred,
                Condition = !bulk && !deferred
                    ? scenario.PriorTag.ToString()
                    : null,
            },
            cancellationToken);
    }

    /// <summary>Sends a deferred write and returns the route of its result; for a bulk, of its only part.</summary>
    private async Task<string> AcceptDeferredImportWriteAsync(
        ImportScenario scenario,
        int write,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendImportWriteAsync(scenario, write, cancellationToken);
        RequireOutcome(HttpStatusCode.Accepted, response.StatusCode);
        var transaction = response
            .Headers
            .GetValues("Set-Txn")
            .Single();

        if (!s_importWrites[write].Bulk)
        {
            return "AsyncResults/" + transaction;
        }

        using var directory = await SendAsync(HttpMethod.Get, "AsyncResults/" + transaction, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, directory.StatusCode);

        return Assert
            .Single(
                ScimCompletionDirectory.Read(
                    await ReadAsync(directory, cancellationToken),
                    DirectoryOf(response),
                    transaction))
            .Value
            .PathAndQuery["/scim/".Length..];
    }

    /// <summary>
    /// Sends the write and, when it is deferred, waits for its completion and records the completion event.
    /// </summary>
    private async Task CompleteImportWriteAsync(
        ImportScenario scenario,
        int write,
        CancellationToken cancellationToken
    )
    {
        if (!s_importWrites[write].Deferred)
        {
            using var response = await SendImportWriteAsync(scenario, write, cancellationToken);
            RequireOutcome(HttpStatusCode.OK, response.StatusCode);

            return;
        }

        var route = await AcceptDeferredImportWriteAsync(scenario, write, cancellationToken);
        var compact = await ResultAsync(route, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(compact, Authority.Issuer, Authority.Audience, _authority.Key);
        scenario.Observed.Add(
            claims
                .GetProperty("events")
                .EnumerateObject()
                .Single()
                .Name);

        RequireOutcome(1, (await ReceiveImportSetsAsync(scenario, "completions", cancellationToken)).Sets.Count);
    }

    /// <summary>Runs every kind of public write in order, consuming the events each one publishes.</summary>
    private async Task RunEveryImportWriteAsync(
        ImportScenario scenario,
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        for (var write = 0; write < s_importWrites.Length; write++)
        {
            await CompleteImportWriteAsync(scenario, write, cancellationToken);
            await ConsumeImportEventsAsync(scenario, cancellationToken);
        }
    }
}
