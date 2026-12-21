using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string StaleVersion = "\"unknown\"";
    private const string StaleDetail = "A request precondition was not met.";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task PostBulk_OneStalePatchAmongTwoLeasedPairs_Returns412AtItsIndexAndEachOtherResultAtItsOwn(
        int staleIndex
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithRoomAsync(4, cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var ids = await ArrangeUsersAsync(host, 4, cancellationToken);

        // Act
        using var result = await host.PostAsync(IndexedPatches(ids, staleIndex), cancellationToken);
        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var current = new string?[ids.Length];
        for (var index = 0; index < ids.Length; index++)
        {
            using var latest = await host.Client.GetAsync(
                new Uri("Users/" + ids[index], UriKind.Relative),
                cancellationToken);

            current[index] = latest.Headers.ETag?.ToString();
        }

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(4, rows.GetArrayLength());
        Assert.Equal(2, host.Isolation.LockRequests);
        Assert.Equal(4, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(
            ids
                .Select(id => ((string?)"PATCH", (string?)("https://bulk.example/scim/Users/" + id)))
                .ToArray(),
            rows
                .EnumerateArray()
                .Select(row => (Text(row, "method"), Text(row, "location")))
                .ToArray());

        AssertStale(rows[staleIndex]);
        Assert.Equal(((string?)null, 1L), (stored[ids[staleIndex]].DisplayName, stored[ids[staleIndex]].Revision));
        Assert.All(
            OtherIndexes(ids.Length, staleIndex),
            index =>
            {
                Assert.Equal(current[index], Text(rows[index], "version"));
                AssertPatched(rows[index], ids[index], "value" + index, stored[ids[index]]);
            });

        Assert.Equal(7, journal);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(2, null)]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    public async Task PostBulk_OneStalePatchInASerialRequestBelowTheThreshold_Returns412AtItsIndexAndKeepsTheOthers(
        int staleIndex,
        int? failOnErrors
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartSerialAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var ids = await ArrangeUsersAsync(host, 3, cancellationToken);

        // Act
        using var result = await host.PostAsync(IndexedPatches(ids, staleIndex), failOnErrors, cancellationToken);
        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(3, rows.GetArrayLength());
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal(
            ids
                .Select(id => "https://bulk.example/scim/Users/" + id)
                .ToArray(),
            rows
                .EnumerateArray()
                .Select(row => Text(row, "location"))
                .ToArray());

        AssertStale(rows[staleIndex]);
        Assert.Null(stored[ids[staleIndex]].DisplayName);
        Assert.All(
            OtherIndexes(ids.Length, staleIndex),
            index => AssertPatched(rows[index], ids[index], "value" + index, stored[ids[index]]));

        Assert.Equal(5, journal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PostBulk_OneStalePatchInASerialRequestAtTheThreshold_KeepsEarlierResultsAndReports424ForLaterOnes(
        int staleIndex
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartSerialAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var ids = await ArrangeUsersAsync(host, 3, cancellationToken);

        // Act
        using var result = await host.PostAsync(IndexedPatches(ids, staleIndex), 1, cancellationToken);
        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(3, rows.GetArrayLength());
        Assert.Equal(0, host.Isolation.LockRequests);
        AssertStale(rows[staleIndex]);
        for (var index = 0; index < staleIndex; index++)
        {
            Assert.Equal("200", Text(rows[index], "status"));
            Assert.Equal(
                ids[index],
                Text(
                    rows[index]
                        .GetProperty("response"),
                    "id"));

            Assert.Equal("value" + index, stored[ids[index]].DisplayName);
        }

        for (var index = staleIndex + 1; index < ids.Length; index++)
        {
            var skipped = rows[index]
                .GetProperty("response");

            Assert.Equal("424", Text(rows[index], "status"));
            Assert.Equal("https://bulk.example/scim/Users/" + ids[index], Text(rows[index], "location"));
            Assert.Equal("424", Text(skipped, "status"));
            Assert.False(skipped.TryGetProperty("scimType", out _));
            Assert.Equal(ThresholdDetail, Text(skipped, "detail"));
            Assert.Null(stored[ids[index]].DisplayName);
            Assert.Equal(1, stored[ids[index]].Revision);
        }

        Assert.Equal(3 + staleIndex, journal);
    }

    [Fact]
    public async Task PostBulk_SecondPatchOfALeasedPairCommitsFirst_ReturnsEachResultAtItsOwnIndex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commits = new AfterBulkCommit(_ => committed.TrySetResult());
        host.AfterCommit = commits;

        // WHY: The first operation starts its write only after a commit happened, which can then only be the
        // commit of the second operation.
        host.Isolation.AfterMeet = (id, callbackCancellationToken) => id == ids[0]
            ? committed.Task.WaitAsync(callbackCancellationToken)
            : Task.CompletedTask;

        // Act
        using var result = await host.PostAsync(IndexedPatches(ids, -1), cancellationToken);
        var rows = result.Operations;
        var current = await CurrentVersionsAsync(host, ids, cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(rows));
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.Equal(2, commits.Commits);
        for (var index = 0; index < ids.Length; index++)
        {
            var response = rows[index]
                .GetProperty("response");

            Assert.Equal("https://bulk.example/scim/Users/" + ids[index], Text(rows[index], "location"));
            Assert.Equal(ids[index], Text(response, "id"));
            Assert.Equal("value" + index, Text(response, "displayName"));
            Assert.Equal(current[index], Text(rows[index], "version"));
            Assert.Equal("value" + index, stored[ids[index]].DisplayName);
        }
    }

    private static int[] OtherIndexes(
        int count,
        int excluded
    ) => Enumerable
        .Range(0, count)
        .Where(index => index != excluded)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static void AssertPatched(
        JsonElement row,
        string id,
        string displayName,
        ScimResourceRecord stored
    )
    {
        var response = row.GetProperty("response");
        Assert.Equal("200", Text(row, "status"));
        Assert.Equal(id, Text(response, "id"));
        Assert.Equal(displayName, Text(response, "displayName"));
        Assert.Equal((displayName, 2L), (stored.DisplayName, stored.Revision));
    }

    private static void AssertStale(
        JsonElement row
    )
    {
        var failure = row.GetProperty("response");
        Assert.Equal("412", Text(row, "status"));
        Assert.False(row.TryGetProperty("version", out _));
        Assert.Equal("412", Text(failure, "status"));
        Assert.False(failure.TryGetProperty("scimType", out _));
        Assert.Equal(StaleDetail, Text(failure, "detail"));
    }

    private static string IndexedPatches(
        string[] ids,
        int staleIndex
    ) => string.Join(
        ',',
        ids.Select((id, index) => DisplayNamePatch(
            id,
            "value" + index,
            index == staleIndex
                ? StaleVersion
                : null)));

    private static async Task<string[]> ArrangeUsersAsync(
        BulkHost host,
        int count,
        CancellationToken cancellationToken
    )
    {
        var ids = new string[count];
        for (var index = 0; index < count; index++)
        {
            ids[index] = (await ArrangeNamedResourceAsync(host, "/Users", "person" + index, cancellationToken))[7..];
        }

        return ids;
    }

    private static Task<BulkHost> StartSerialAsync(
        CancellationToken cancellationToken
    ) => BulkHost.StartAsync(
        builder => builder.Services.AddSingleton(
            new ScimBulkOptions
            {
                // WHY: The endpoint reads the last registration; the default host allows two operations only.
                MaxOperations = 3,
                MaxPayloadBytes = 4096,
                ForceSerial = true,
            }),
        cancellationToken);
}
