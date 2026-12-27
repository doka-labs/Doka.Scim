using System.Text.RegularExpressions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    /// <summary>One message block of the cleanup.</summary>
    private const int MessageBlock = 64;

    /// <summary>One recovery block of the cleanup.</summary>
    private const int RecoveryBlock = 32;

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_FullBlockOfDueMessages_ReadsEachTableAsOftenAsForOneMessage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var single = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeRetiredMessagesAsync(single, 1);
        await using var block = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeRetiredMessagesAsync(block, MessageBlock);

        // Act
        var one = await CleanObservedAsync(single);
        var full = await CleanObservedAsync(block);

        // Assert
        Assert.Equal((1, MessageBlock), (one.Deleted("Messages"), full.Deleted("Messages")));
        Assert.Equal(one.Reads, full.Reads);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_FullBlockOfDueRecoveries_ReadsEachTableAsOftenAsForOneRecovery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var single = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeFinishedRecoveriesAsync(single, 1);
        await using var block = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel);
        await ArrangeFinishedRecoveriesAsync(block, RecoveryBlock);

        // Act
        var one = await CleanObservedAsync(single);
        var full = await CleanObservedAsync(block);

        // Assert
        Assert.Equal((1, RecoveryBlock), (one.Deleted("Recoveries"), full.Deleted("Recoveries")));
        Assert.Equal(RecoveryBlock * one.Deleted("Notices"), full.Deleted("Notices"));
        Assert.Equal(one.Reads, full.Reads);
    }

    // WHY: The four messages share one block, so a decision that a lookup attributes to the wrong message shows here.
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_BlockOfUnlikeMessages_RemovesOnlyTheRecordsWithoutAnOpenIncident(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await DeliveryLine.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new ScimDeliveryOptions { RetiredHistoryRetention = TimeSpan.FromDays(1) });

        await line.ArrangeBlockedDeactivationAsync("cleared");
        await line.ArrangeBlockedDeactivationAsync("open");
        await line.DispatchRepeatedlyAsync(2);

        // WHY: The unmet prerequisite would hold back a delivery, so only the messages finished below carry one.
        line.Profile = CreateDependentProfile();
        var confirmed = await line.CreateUserAsync("confirmed");
        var expired = await line.CreateUserAsync("expired");
        await FinishAsync(line, confirmed, line.Clock.GetUtcNow());
        await FinishAsync(line, expired, line.Clock.GetUtcNow() - TimeSpan.FromDays(100));
        var open = await line
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .Where(message => message.RecoveryId != null)
            .OrderBy(message => message.Id)
            .FirstAsync(TestCancellationToken);

        await line
            .Db
            .Set<ScimDeliveryMessage>()
            .Where(message => message.Id == open.Id)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(message => message.Payload, "{}")
                    .SetProperty(message => message.PayloadState, ScimDeliveryPayloadState.Stored),
                TestCancellationToken);

        await line
            .Db
            .Set<ScimRecoveryRecord>()
            .Where(record => record.Id == open.RecoveryId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(record => record.Cleared, (long?)null),
                TestCancellationToken);

        line.Clock.Advance(TimeSpan.FromDays(1));

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var kept = await line
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .ToListAsync(TestCancellationToken);

        Assert.Equal(
            new[] { open.ResourceId, confirmed }
                .Order(StringComparer.Ordinal)
                .ToArray(),
            kept
                .Select(message => message.ResourceId)
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.All(kept, message => Assert.Null(message.Payload));
        Assert.Equal(
            kept
                .Select(message => message.Id)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            await OwnersAsync(
                line
                    .Db
                    .Set<ScimDeliveryTransitionRecord>()
                    .Select(transition => transition.Message)));

        Assert.Equal(
            [
                kept.Single(message => message.ResourceId == confirmed)
                    .Id,
            ],
            await OwnersAsync(
                line
                    .Db
                    .Set<ScimDeliveryDependency>()
                    .Select(link => link.Message)));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MessagesAtTheirCutoffs_RemovesOnlyWhatEachRetentionReleases(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var options = new ScimDeliveryOptions
        {
            PayloadRetention = TimeSpan.FromDays(10),
            RetiredPayloadRetention = TimeSpan.FromDays(20),
            RetiredHistoryRetention = TimeSpan.FromDays(30),
            HistoryRetention = TimeSpan.FromDays(40),
        };

        await using var line = await DeliveryLine.StartAsync(Server, databaseLevel, efLevel, options);
        var now = line.Clock.GetUtcNow();
        var expected = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (state, values, record) in new[]
            {
                (ScimDeliveryState.Confirmed, options.PayloadRetention, options.HistoryRetention),
                (ScimDeliveryState.Superseded, options.RetiredPayloadRetention, options.RetiredHistoryRetention),
                (ScimDeliveryState.Cancelled, options.RetiredPayloadRetention, options.RetiredHistoryRetention),
            })
        {
            var early = TimeSpan.FromTicks(1);
            expected[await FinishedAsync(state, "{}", now - values)] = false;
            expected[await FinishedAsync(state, "{}", now - values + early)] = true;
            expected[await FinishedAsync(state, null, now - record + early)] = false;
            await FinishedAsync(state, null, now - record);
        }

        // Act
        await line
            .Worker()
            .DispatchAsync(TestCancellationToken);

        // Assert
        var kept = await line
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .ToDictionaryAsync(
                message => message.ResourceId,
                message => message.Payload is not null,
                StringComparer.Ordinal,
                TestCancellationToken);

        Assert.Equal(expected, kept);

        async Task<string> FinishedAsync(
            ScimDeliveryState state,
            string? payload,
            DateTimeOffset finished
        )
        {
            // WHY: The test awaits every call before the line is disposed.
            // ReSharper disable AccessToDisposedClosure
            var user = await line.CreateUserAsync($"{state}{payload?.Length}{finished.UtcTicks}");
            await line
                .Db
                .Set<ScimDeliveryMessage>()
                .Where(message => message.ResourceId == user)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(message => message.State, state)
                        .SetProperty(message => message.Finished, finished.UtcTicks)
                        .SetProperty(message => message.Payload, payload)
                        .SetProperty(
                            message => message.PayloadState,
                            payload is null
                                ? ScimDeliveryPayloadState.Removed
                                : ScimDeliveryPayloadState.Stored),
                    TestCancellationToken);

            // ReSharper restore AccessToDisposedClosure

            return user;
        }
    }

    /// <summary>Lists the messages that own at least one row of a child table.</summary>
    private static async Task<string[]> OwnersAsync(
        IQueryable<string> messages
    ) => (await messages
            .Distinct()
            .ToListAsync(TestCancellationToken))
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>Lets every message wait for the same other user.</summary>
    private static ScimDeliveryProfile CreateDependentProfile() => new(
        "tenant",
        "idp",
        "app",
        "account",
        1,
        ScimIdentityResourceTypes.User,
        [new ScimFilterPath(null, "active", null)],
        (_, _) => [new ScimTargetDependency("other", "User", "required")]);

    /// <summary>Records the message of a user as confirmed at one instant, with its values still stored.</summary>
    private static Task<int> FinishAsync(
        DeliveryLine line,
        string user,
        DateTimeOffset finished
    ) => line
        .Db
        .Set<ScimDeliveryMessage>()
        .Where(message => message.ResourceId == user)
        .ExecuteUpdateAsync(
            setters => setters
                .SetProperty(message => message.State, ScimDeliveryState.Confirmed)
                .SetProperty(message => message.Finished, finished.UtcTicks),
            TestCancellationToken);

    /// <summary>
    /// Retires one message through its recovery and stores the others as retired by the same recovery, all of them
    /// past their retention.
    /// </summary>
    private static async Task ArrangeRetiredMessagesAsync(
        DeliveryLine line,
        int count
    )
    {
        await ArrangeFinishedRecoveriesAsync(line, 1);
        var recovery = await line.ReadRecoveryAsync();
        for (var number = 1; number < count; number++)
        {
            await line.CreateUserAsync("user" + number.ToString(CultureInfo.InvariantCulture));
        }

        await line
            .Db
            .Set<ScimDeliveryMessage>()
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(message => message.State, ScimDeliveryState.Superseded)
                    .SetProperty(message => message.RecoveryId, recovery.Id)
                    .SetProperty(message => message.Finished, recovery.Finished),
                TestCancellationToken);
    }

    /// <summary>Repairs one blocked deactivation per recovery and lets their retention pass.</summary>
    private static async Task ArrangeFinishedRecoveriesAsync(
        DeliveryLine line,
        int count
    )
    {
        for (var number = 0; number < count; number++)
        {
            await line.ArrangeBlockedDeactivationAsync("blocked" + number.ToString(CultureInfo.InvariantCulture));
            await line
                .Worker()
                .DispatchAsync(TestCancellationToken);
        }

        line.Clock.Advance(TimeSpan.FromDays(90));
    }

    /// <summary>Runs one pass on a context of its own and returns its statements.</summary>
    private static async Task<CleanupStatements> CleanObservedAsync(
        DeliveryLine line
    )
    {
        var statements = new CleanupStatements();
        await line
            .Worker(line.Open(statements))
            .DispatchAsync(TestCancellationToken);

        return statements;
    }

    /// <summary>Counts the queries by the table they start from and the removed rows by their table.</summary>
    private sealed partial class CleanupStatements : DbCommandInterceptor
    {
        private readonly SortedDictionary<string, int> _deletes = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _reads = new(StringComparer.Ordinal);

        internal string[] Reads => _reads
            .Select(read => read.Key + ": " + read.Value.ToString(CultureInfo.InvariantCulture))
            .ToArray();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Record(command, eventData);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Record(command, eventData);

            return ValueTask.FromResult(result);
        }

        internal int Deleted(
            string table
        ) => _deletes.GetValueOrDefault("App_ScimDelivery" + table);

        private void Record(
            DbCommand command,
            CommandEventData eventData
        )
        {
            // WHY: A nested query can name other tables, so only the first table of a query counts.
            if (eventData.CommandSource == CommandSource.LinqQuery
                && FirstTable()
                    .Match(command.CommandText) is { Success: true } first)
            {
                var table = first.Groups[1].Value;
                _reads[table] = _reads.GetValueOrDefault(table) + 1;
            }

            foreach (var match in DeletedTable()
                .Matches(command.CommandText)
                .AsEnumerable())
            {
                var table = match.Groups[1].Value;
                _deletes[table] = _deletes.GetValueOrDefault(table) + 1;
            }
        }

        [GeneratedRegex("""FROM [`"\[](\w+)""")]
        private static partial Regex FirstTable();

        [GeneratedRegex("""DELETE FROM [`"\[](\w+)""")]
        private static partial Regex DeletedTable();
    }
}
