using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string TwoDeletesBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"DELETE","path":"/Users/first"},{"method":"DELETE","path":"/Users/second"}]}
        """;

    private const string ForwardReferenceBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"PATCH","path":"/Users/bulkId:a","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"active","value":false}]}},
        {"method":"POST","bulkId":"a","path":"/Users","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
        "userName":"alice"}},
        {"method":"DELETE","path":"/Users/bulkId:a","version":"\"stale\""}]}
        """;

    [Fact]
    public async Task GetBulkDirectory_EveryChildVisible_ListsBothIndexes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptTwoDeletesAsync(cancellationToken);

        // Act
        using var all = await SendAsync(HttpMethod.Get, bulk.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        using var allLinks = JsonDocument.Parse(await all.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            [0, 1],
            ScimCompletionDirectory
                .Read(allLinks.RootElement, bulk.Directory, bulk.Txn)
                .Keys
                .Order());
    }

    [Fact]
    public async Task GetBulkDirectory_OneChildHidden_ReturnsANewValidatorListingOnlyTheVisibleChild()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptTwoDeletesAsync(cancellationToken);
        var originalTag = await ReadDirectoryTagAsync(bulk.Path, cancellationToken);
        _authority.CanReadHistoricalSubject = id => id == "second";

        // Act
        using var restricted = await SendAsync(
            HttpMethod.Get,
            bulk.Path,
            new AsyncSend { NoneMatch = originalTag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, restricted.StatusCode);
        Assert.NotEqual(
            originalTag,
            Assert
                .IsType<EntityTagHeaderValue>(restricted.Headers.ETag, exactMatch: false)
                .ToString());

        using var reduced = JsonDocument.Parse(await restricted.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            1,
            Assert.Single(ScimCompletionDirectory.Read(reduced.RootElement, bulk.Directory, bulk.Txn))
                .Key);
    }

    [Fact]
    public async Task HeadBulkDirectory_UnchangedVisibility_Returns304WithoutBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptTwoDeletesAsync(cancellationToken);
        _authority.CanReadHistoricalSubject = id => id == "second";
        var restrictedTag = await ReadDirectoryTagAsync(bulk.Path, cancellationToken);

        // Act
        using var same = await SendAsync(
            HttpMethod.Head,
            bulk.Path,
            new AsyncSend { NoneMatch = restrictedTag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
        Assert.Empty(await same.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Fact]
    public async Task GetBulkChild_HiddenChild_Returns404WithoutValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptTwoDeletesAsync(cancellationToken);
        _authority.CanReadHistoricalSubject = id => id == "second";

        // Act
        using var hidden = await SendAsync(
            HttpMethod.Get,
            bulk.Path + "/0",
            new AsyncSend { NoneMatch = "*" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Null(hidden.Headers.ETag);
    }

    [Fact]
    public async Task GetBulkDirectory_NoChildVisible_ReturnsAnEmptyLinksetUnderANewValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptTwoDeletesAsync(cancellationToken);
        _authority.CanReadHistoricalSubject = id => id == "second";
        var restrictedTag = await ReadDirectoryTagAsync(bulk.Path, cancellationToken);
        _authority.CanReadHistoricalSubject = _ => false;

        // Act
        using var empty = await SendAsync(
            HttpMethod.Get,
            bulk.Path,
            new AsyncSend { NoneMatch = restrictedTag },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.NotEqual(
            restrictedTag,
            Assert
                .IsType<EntityTagHeaderValue>(empty.Headers.ETag, exactMatch: false)
                .ToString());

        using var emptyLinks = JsonDocument.Parse(await empty.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            0,
            emptyLinks
                .RootElement
                .GetProperty("linkset")
                .GetArrayLength());

        Assert.Empty(ScimCompletionDirectory.Read(emptyLinks.RootElement, bulk.Directory, bulk.Txn));
    }

    [Fact]
    public async Task HeadBulkDirectory_OtherActor_Returns404WithoutValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptTwoDeletesAsync(cancellationToken);
        _authority.CanReadHistoricalSubject = _ => false;
        var emptyTag = await ReadDirectoryTagAsync(bulk.Path, cancellationToken);

        // Act
        using var foreign = await SendAsync(
            HttpMethod.Head,
            bulk.Path,
            new AsyncSend
            {
                Actor = "other",
                NoneMatch = emptyTag,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Null(foreign.Headers.ETag);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBulkDirectory_DeferredBulk_ListsEveryOperationAsALinksetEntry(
        bool requireSingleIfMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.RequireSingleIfMatch = requireSingleIfMatch;
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(ForwardReferenceBulk) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        var txn = pending
            .Headers
            .GetValues("Set-Txn")
            .Single();

        // Act
        using var navigation = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, navigation.StatusCode);
        Assert.Equal("application/linkset+json", navigation.Content.Headers.ContentType?.MediaType);
        using var links = JsonDocument.Parse(await navigation.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            3,
            ScimCompletionDirectory.Read(links.RootElement, DirectoryOf(pending), txn)
                .Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBulkChild_BeforeTheWorkerRuns_Returns202(
        bool requireSingleIfMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (txn, _) = await AcceptForwardReferenceBulkAsync(requireSingleIfMatch, cancellationToken);

        // Act
        using var childPending = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn + "/0", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, childPending.StatusCode);
        Assert.Equal(txn + ":0", Assert.Single(childPending.Headers.GetValues("Set-Txn")));
        Assert.Empty(await childPending.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false, 0, "PATCH", "200", null)]
    [InlineData(false, 1, "POST", "201", "a")]
    [InlineData(false, 2, "DELETE", "412", null)]
    [InlineData(true, 0, "PATCH", "200", null)]
    [InlineData(true, 1, "POST", "201", "a")]
    [InlineData(true, 2, "DELETE", "412", null)]
    public async Task GetBulkChild_CompletedPart_CarriesItsOriginalIndexMethodStatusAndBulkId(
        bool requireSingleIfMatch,
        int index,
        string method,
        string status,
        string? bulkId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (txn, entries) = await AcceptForwardReferenceBulkAsync(requireSingleIfMatch, cancellationToken);
        _authority.CanRun = true;

        // Act
        var claims = await ReadBulkChildCompletionAsync(entries[index], cancellationToken);

        // Assert
        Assert.Equal(
            FormattableString.Invariant($"{txn}:{index}"),
            claims
                .GetProperty("txn")
                .GetString());

        var result = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            method,
            result
                .GetProperty("method")
                .GetString());

        Assert.Equal(
            status,
            result
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            bulkId,
            result.TryGetProperty("bulkId", out var assigned)
                ? assigned.GetString()
                : null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBulkChild_EveryCompletedPart_NamesTheSubjectOfTheForwardReference(
        bool requireSingleIfMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, entries) = await AcceptForwardReferenceBulkAsync(requireSingleIfMatch, cancellationToken);
        _authority.CanRun = true;

        // Act
        List<JsonElement> completions = [];
        foreach (var entry in entries
            .OrderBy(item => item.Key)
            .Select(item => item.Value))
        {
            completions.Add(await ReadBulkChildCompletionAsync(entry, cancellationToken));
        }

        // Assert
        var subjects = completions
            .Select(claims => claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString())
            .ToArray();

        Assert.Single(subjects.Distinct());
        Assert.All(
            completions,
            claims => Assert.Equal(
                Authority.Issuer + subjects[0],
                claims
                    .GetProperty("events")
                    .GetProperty(ScimEventUris.AsyncResponse)
                    .GetProperty("location")
                    .GetString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBulkChild_DeleteWithAStaleVersion_ReturnsA412ScimError(
        bool requireSingleIfMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, entries) = await AcceptForwardReferenceBulkAsync(requireSingleIfMatch, cancellationToken);
        _authority.CanRun = true;

        // Act
        var claims = await ReadBulkChildCompletionAsync(entries[2], cancellationToken);

        // Assert
        var response = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("response");

        Assert.Equal(
            "412",
            response
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    response
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(
            string.IsNullOrWhiteSpace(
                response
                    .GetProperty("detail")
                    .GetString()));

        Assert.False(response.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task GetBulkChild_SuccessfulPart_ReturnsTheSubjectAndItsVersion(
        bool requireSingleIfMatch,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, entries) = await AcceptForwardReferenceBulkAsync(requireSingleIfMatch, cancellationToken);
        _authority.CanRun = true;

        // Act
        var claims = await ReadBulkChildCompletionAsync(entries[index], cancellationToken);

        // Assert
        var result = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        var response = result.GetProperty("response");
        Assert.Equal(
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString(),
            "/Users/"
            + response
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            response
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            result
                .GetProperty("version")
                .GetString());
    }

    private async Task<AcceptedBulk> AcceptTwoDeletesAsync(
        CancellationToken cancellationToken
    )
    {
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(TwoDeletesBulk) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        return new AcceptedBulk(txn, "AsyncResults/" + txn, DirectoryOf(accepted));
    }

    private async Task<string> ReadDirectoryTagAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var directory = await SendAsync(HttpMethod.Get, path, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, directory.StatusCode);

        return Assert
            .IsType<EntityTagHeaderValue>(directory.Headers.ETag, exactMatch: false)
            .ToString();
    }

    private async Task<(string Txn, IReadOnlyDictionary<int, Uri> Entries)> AcceptForwardReferenceBulkAsync(
        bool requireSingleIfMatch,
        CancellationToken cancellationToken
    )
    {
        _authority.RequireSingleIfMatch = requireSingleIfMatch;
        using var pending = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(ForwardReferenceBulk) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, pending.StatusCode);
        var txn = pending
            .Headers
            .GetValues("Set-Txn")
            .Single();

        using var navigation = await SendAsync(HttpMethod.Get, "AsyncResults/" + txn, cancellationToken);
        using var links = JsonDocument.Parse(await navigation.Content.ReadAsByteArrayAsync(cancellationToken));

        return (txn, ScimCompletionDirectory.Read(links.RootElement, DirectoryOf(pending), txn));
    }

    private async Task<JsonElement> ReadBulkChildCompletionAsync(
        Uri entry,
        CancellationToken cancellationToken
    )
    {
        var child = await ResultAsync(entry.PathAndQuery["/scim/".Length..], cancellationToken);

        return await ScimSetCodec.VerifyAsync(child, Authority.Issuer, Authority.Audience, _authority.Key);
    }

    private sealed record AcceptedBulk(
        string Txn,
        string Path,
        Uri Directory
    );
}
