using System.Globalization;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string QualifiedDuplicateUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"discarded","UserName":"selected"}""";

    private const string QualifiedDuplicatePatch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"First","Value":"discarded"}]}""";

    private const string QualifiedDuplicateSearch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"count":9,"Count":0,"startIndex":1}
        """;

    private const string QualifiedDuplicateBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","bulkId":"one","path":"/%55sers",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"discarded","username":"bulk"}},
        {"method":"POST","bulkId":"two","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
        "userName":"never","active":true,"active":false}}]}
        """;

    private const string QualifiedPostUse = "post";
    private const string QualifiedPatchUse = "patch";
    private const string QualifiedSearchUse = "search";
    private const string QualifiedBulkUse = "bulk";

    [Fact]
    public async Task PostUser_QualifiedDuplicateFromAnotherBinding_Returns400WithoutTheDiscardedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QualifiedDuplicateUser) { Actor = "foreign" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var error = await ReadAsync(rejected, cancellationToken);
        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.DoesNotContain("discarded", error.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("other-tenant")]
    [InlineData("other-source")]
    public async Task PostUser_QualifiedDuplicateFromAnIsolatedProvisioningScope_Returns400(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);

        // Act
        using var isolated = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QualifiedDuplicateUser) { Actor = actor },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, isolated.StatusCode);
    }

    [Fact]
    public async Task PostUser_QualifiedDuplicate_CreatesTheUserWithTheSelectedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", QualifiedDuplicateUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(
            "selected",
            (await ReadAsync(created, cancellationToken))
            .GetProperty("userName")
            .GetString());
    }

    [Fact]
    public async Task PutUser_QualifiedDuplicateWithoutAgreementForTheMethod_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        var route = await CreateQualifiedDuplicateUserAsync(cancellationToken);

        // Act
        using var unqualifiedMethod = await SendAsync(HttpMethod.Put, route, QualifiedDuplicateUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, unqualifiedMethod.StatusCode);
    }

    [Fact]
    public async Task PatchUser_QualifiedDuplicateValue_AppliesTheSelectedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        var route = await CreateQualifiedDuplicateUserAsync(cancellationToken);

        // Act
        using var changed = await SendAsync(HttpMethod.Patch, route, QualifiedDuplicatePatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(
            "First",
            (await ReadAsync(changed, cancellationToken))
            .GetProperty("displayName")
            .GetString());
    }

    [Fact]
    public async Task PatchUser_QualifiedDuplicateOperationName_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        var route = await CreateQualifiedDuplicateUserAsync(cancellationToken);

        // Act
        using var invalidPatch = await SendAsync(
            HttpMethod.Patch,
            route,
            QualifiedDuplicatePatch.Replace("\"op\":", "\"op\":\"remove\",\"Op\":", StringComparison.Ordinal),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalidPatch.StatusCode);
    }

    [Fact]
    public async Task PostSearch_QualifiedDuplicateCount_UsesTheSelectedCount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        await CreateQualifiedDuplicateUserAsync(cancellationToken);

        // Act
        using var search = await SendAsync(
            HttpMethod.Post,
            "Users/.search",
            QualifiedDuplicateSearch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        var page = await ReadAsync(search, cancellationToken);
        Assert.Equal(
            1,
            page
                .GetProperty("totalResults")
                .GetInt32());

        Assert.False(page.TryGetProperty("Resources", out var rows) && rows.GetArrayLength() > 0);
    }

    [Fact]
    public async Task PostBulk_QualifiedDuplicates_CreatesTheSelectedPartAndRejectsTheAmbiguousOne()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);

        // Act
        using var batch = await SendAsync(HttpMethod.Post, "Bulk", QualifiedDuplicateBulk, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        var operations = (await ReadAsync(batch, cancellationToken)).GetProperty("Operations");
        Assert.Equal("201", PartStatus(operations[0]));
        Assert.Equal(
            "bulk",
            operations[0]
                .GetProperty("response")
                .GetProperty("userName")
                .GetString());

        Assert.Equal("400", PartStatus(operations[1]));
        Assert.False(
            operations[1]
                .GetProperty("response")
                .TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task GetAsyncResult_QualifiedDuplicate_CompletesWithTheSelectedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QualifiedDuplicateUser.Replace("selected", "async", StringComparison.Ordinal))
            {
                Async = true,
            },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        _authority.CanRun = true;

        // Act
        var signed = await ResultAsync(
            "AsyncResults/"
            + pending
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        // Assert
        var completion = (await ScimSetCodec.VerifyAsync(signed, Authority.Issuer, Authority.Audience, _authority.Key))
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "async",
            completion
                .GetProperty("response")
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task GetAsyncResult_QualifiedDuplicateWhoseAgreementChangedBeforeTheRun_CompletesWith403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        _authority.CanRun = false;
        using var changedBinding = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QualifiedDuplicateUser.Replace("selected", "revoked", StringComparison.Ordinal))
            {
                Async = true,
            },
            cancellationToken);

        _authority.DuplicateVersion = "r2";
        _authority.CanRun = true;

        // Act
        var denied = await ResultAsync(
            "AsyncResults/"
            + changedBinding
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(denied, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "403",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(0, "403")]
    [InlineData(1, "201")]
    public async Task GetBulkChild_QualifiedDuplicateWhoseAgreementChangedBeforeTheRun_FailsOnlyTheQualifiedPart(
        int index,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        _authority.CanRun = false;
        using var queuedBatch = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                QualifiedDuplicateBulk
                    .Replace("\"bulk\"", "\"blocked\"", StringComparison.Ordinal)
                    .Replace("\"never\",\"active\":true,\"active\":false", "\"independent\"", StringComparison.Ordinal))
            {
                Async = true,
            },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queuedBatch.StatusCode);
        var directory = "AsyncResults/"
            + queuedBatch
                .Headers
                .GetValues("Set-Txn")
                .Single();

        _authority.DuplicateVersion = "r3";
        _authority.CanRun = true;

        // Act
        var token = await ResultAsync(
            directory + "/" + index.ToString(CultureInfo.InvariantCulture),
            cancellationToken);

        // Assert
        var entry = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            status,
            entry
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(QualifiedPostUse, "r1 POST /Users 1")]
    [InlineData(QualifiedPatchUse, "r1 PATCH /Users/{id} 1")]
    [InlineData(QualifiedSearchUse, "r1 POST /Users/.search 1")]
    [InlineData(QualifiedBulkUse, "r1 POST /Bulk 1")]
    public async Task QualifiedDuplicateRequest_EachRequestKind_RecordsOneUseOfTheAgreement(
        string request,
        string use
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        var route = request is QualifiedPatchUse or QualifiedSearchUse
            ? await CreateQualifiedDuplicateUserAsync(cancellationToken)
            : null;

        // Act
        using var response = request switch
        {
            QualifiedPostUse => await SendAsync(HttpMethod.Post, "Users", QualifiedDuplicateUser, cancellationToken),
            QualifiedPatchUse => await SendAsync(
                HttpMethod.Patch,
                Assert.IsType<string>(route, exactMatch: false),
                QualifiedDuplicatePatch,
                cancellationToken),
            QualifiedSearchUse => await SendAsync(
                HttpMethod.Post,
                "Users/.search",
                QualifiedDuplicateSearch,
                cancellationToken),
            _ => await SendAsync(HttpMethod.Post, "Bulk", QualifiedDuplicateBulk, cancellationToken),
        };

        // Assert
        Assert.Contains(use, _authority.DuplicateUses);
    }

    [Fact]
    public async Task PatchUser_QualifiedDuplicates_KeepOnlyTheSelectedValuesInJournalMappingsAndOutbox()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartQualifyingDuplicatesAsync(cancellationToken);
        var route = await CreateQualifiedDuplicateUserAsync(cancellationToken);

        // Act
        using var changed = await SendAsync(HttpMethod.Patch, route, QualifiedDuplicatePatch, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            1,
            await db
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        var effects = await db
            .DuplicateEffects
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        Assert.Equal(4, effects.Count);
        Assert.All(
            effects.GroupBy(item => item.Context),
            grouping =>
            {
                Assert.Equal(2, grouping.Count());
                Assert.Contains(("selected", "First"), grouping.Select(item => (item.Name, item.Display)));
                Assert.DoesNotContain("discarded", grouping.SelectMany(item => new[] { item.Name, item.Display }));
            });

        var released = await db
            .Set<ScimDeliveryMessage>()
            .Select(item => EF.Property<string>(item, "Payload"))
            .ToListAsync(cancellationToken);

        Assert.Equal(2, released.Count);
        Assert.Contains(released, payload => payload.Contains("First", StringComparison.Ordinal));
        Assert.DoesNotContain(released, payload => payload.Contains("discarded", StringComparison.Ordinal));
    }

    private async Task RestartQualifyingDuplicatesAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.QualifyDuplicates = true;
        await StartAsync(cancellationToken);
    }

    private async Task<string> CreateQualifiedDuplicateUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", QualifiedDuplicateUser, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return "Users/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();
    }
}
