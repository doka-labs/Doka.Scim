using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string UnconfirmedDetail = "The bulk resource operation could not be confirmed. Its outcome may be "
        + "unknown: read the resource before repeating the operation.";

    [Theory]
    [InlineData(false, null, 1L)]
    [InlineData(true, "value1", 2L)]
    public async Task PostBulk_SecondCommitOfALeasedPairIsLost_KeepsTheFirstResultAndReports500ForTheSecond(
        bool afterCommit,
        string? secondName,
        long secondRevision
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fault = new PairCommitFault(afterCommit);
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 2 });
        await using var host = await StartForCrashAsync(fault, probe, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var versions = await CurrentVersionsAsync(host, ids, cancellationToken);
        host.Isolation.AfterMeet = (id, callbackCancellationToken) => id == ids[1]
            ? fault.FirstCommitted.WaitAsync(callbackCancellationToken)
            : Task.CompletedTask;

        probe.Reset();
        fault.Arm();

        // Act
        using var result = await host.PostAsync(VersionedPatches(ids, versions), cancellationToken);
        fault.Disarm();
        var rows = result.Operations;
        var failure = rows[1]
            .GetProperty("response");

        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await JournalAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("200", Text(rows[0], "status"));
        Assert.Equal("https://bulk.example/scim/Users/" + ids[0], Text(rows[0], "location"));
        Assert.Equal("500", Text(rows[1], "status"));
        Assert.Equal("https://bulk.example/scim/Users/" + ids[1], Text(rows[1], "location"));
        Assert.Equal("500", Text(failure, "status"));
        Assert.False(failure.TryGetProperty("scimType", out _));
        Assert.Equal(UnconfirmedDetail, Text(failure, "detail"));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(2, probe.Peak);
        Assert.Equal(0, probe.Held);
        Assert.Equal("value0", stored[ids[0]].DisplayName);
        Assert.Equal(2, stored[ids[0]].Revision);
        Assert.Contains(ids[0] + "#2", journal);
        Assert.Equal((secondName, secondRevision), (stored[ids[1]].DisplayName, stored[ids[1]].Revision));

        Assert.Equal(afterCommit, journal.Contains(ids[1] + "#2"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_RequestRepeatedAfterTheSecondCommitOfItsLeasedPairWasLost_Returns200ForBothOnce(
        bool afterCommit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fault = new PairCommitFault(afterCommit);
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 2 });
        await using var host = await StartForCrashAsync(fault, probe, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var versions = await CurrentVersionsAsync(host, ids, cancellationToken);
        host.Isolation.AfterMeet = (id, callbackCancellationToken) => id == ids[1]
            ? fault.FirstCommitted.WaitAsync(callbackCancellationToken)
            : Task.CompletedTask;

        fault.Arm();
        using var lost = await host.PostAsync(VersionedPatches(ids, versions), cancellationToken);
        fault.Disarm();
        host.Isolation.AfterMeet = null;

        // Act
        using var repeated = await host.PostAsync(VersionedPatches(ids, versions), cancellationToken);
        var rows = repeated.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await JournalAsync(host, cancellationToken);
        var current = await CurrentVersionsAsync(host, ids, cancellationToken);

        // Assert
        Assert.Equal("500", Text(lost.Operations[1], "status"));
        Assert.Equal(HttpStatusCode.OK, repeated.Status);
        Assert.Equal(
            lost
                .Operations[0]
                .GetRawText(),
            rows[0]
                .GetRawText());

        Assert.Equal("200", Text(rows[1], "status"));
        Assert.Equal(current[0], Text(rows[0], "version"));
        Assert.Equal(current[1], Text(rows[1], "version"));
        Assert.All(ids, (id, index) => Assert.Equal("value" + index, stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(
            ids
                .SelectMany(id => new[] { id + "#1", id + "#2" })
                .Order(StringComparer.Ordinal),
            journal.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task PostBulk_HostStopsBetweenTheCommitsOfALeasedPair_KeepsTheFirstCommitAndReleasesPermitsAndLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var fault = new PairCommitFault(false);
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 2 });
        await using var host = await StartForCrashAsync(fault, probe, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var versions = await CurrentVersionsAsync(host, ids, cancellationToken);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Isolation.AfterMeet = async (id, callbackCancellationToken) =>
        {
            if (id == ids[1])
            {
                await fault.FirstCommitted.WaitAsync(callbackCancellationToken);
                waiting.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, callbackCancellationToken);
            }
        };

        probe.Reset();
        fault.Arm();
        var request = host.PostAsync(VersionedPatches(ids, versions), cancellationToken);
        await ScimAdmissionProbe.ReachedAsync(waiting.Task, request);

        // Act
        await host.StopAtOnceAsync();
        var failure = await Record.ExceptionAsync(() => request);
        while (probe.Held != 0)
        {
            await probe.ReleasedAsync(cancellationToken);
        }

        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await JournalAsync(host, cancellationToken);

        // Assert
        Assert.IsType<HttpRequestException>(failure);
        Assert.Equal(2, probe.Peak);
        Assert.Equal(0, probe.Held);
        Assert.False(host.Isolation.Held);
        Assert.Equal("value0", stored[ids[0]].DisplayName);
        Assert.Equal(2, stored[ids[0]].Revision);
        Assert.Null(stored[ids[1]].DisplayName);
        Assert.Equal(1, stored[ids[1]].Revision);
        Assert.Equal(
            new[] { ids[0] + "#1", ids[0] + "#2", ids[1] + "#1" }.Order(StringComparer.Ordinal),
            journal.Order(StringComparer.Ordinal));
    }

    private static async Task<BulkHost> StartForCrashAsync(
        PairCommitFault fault,
        ScimAdmissionProbe probe,
        CancellationToken cancellationToken
    )
    {
        var host = await BulkHost.StartAsync(
            builder =>
            {
                builder.Services.AddSingleton<IScimAdmissionCoordinator>(probe);
                builder.Services.AddDbContext<HostContext>(options => options.AddInterceptors(fault));
            },
            cancellationToken);

        host.Isolation.LogicalWrite = new ScimLogicalWriteIdentity("rename", "client", "grant");

        return host;
    }

    private static string VersionedPatches(
        string[] ids,
        string[] versions
    ) => string.Join(',', ids.Select((id, index) => DisplayNamePatch(id, "value" + index, versions[index])));

    private static async Task<string[]> CurrentVersionsAsync(
        BulkHost host,
        string[] ids,
        CancellationToken cancellationToken
    )
    {
        var versions = new string[ids.Length];
        for (var index = 0; index < ids.Length; index++)
        {
            using var response = await host.Client.GetAsync(
                new Uri("Users/" + ids[index], UriKind.Relative),
                cancellationToken);

            versions[index] = response.Headers.ETag?.ToString()
                ?? throw new InvalidOperationException("The user carries no version.");
        }

        return versions;
    }

    private static Task<string[]> JournalAsync(
        BulkHost host,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        (db, callbackCancellationToken) => db
            .Set<ScimJournalEntry>()
            .Select(entry => entry.ResourceId + "#" + entry.Revision)
            .ToArrayAsync(callbackCancellationToken),
        cancellationToken);

    // WHY: The first commit of the pair is durable before the second one starts; the second commit is then lost
    // either before the database applied it or after it did, the way a failing connection loses it.
    private sealed class PairCommitFault : DbTransactionInterceptor
    {
        private readonly bool _afterCommit;
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _commits = -1;

        public PairCommitFault(
            bool afterCommit
        )
        {
            _afterCommit = afterCommit;
        }

        internal Task FirstCommitted => _first.Task;

        internal void Arm() => Volatile.Write(ref _commits, 0);

        internal void Disarm() => Volatile.Write(ref _commits, -1);

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_afterCommit
                && Volatile.Read(ref _commits) == 1
                && WritesJournal(eventData.Context))
            {
                throw new LostCommit();
            }

            return new ValueTask<InterceptionResult>(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Volatile.Read(ref _commits) < 0
                || !WritesJournal(eventData.Context))
            {
                return Task.CompletedTask;
            }

            var commits = Interlocked.Increment(ref _commits);
            _first.TrySetResult();

            return _afterCommit && commits == 2
                ? throw new LostCommit()
                : Task.CompletedTask;
        }

        private static bool WritesJournal(
            DbContext? context
        ) => context
                ?.ChangeTracker
                .Entries<ScimJournalEntry>()
                .Any()
            == true;
    }

    private sealed class LostCommit : DbException;
}
