namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines(1, null, new long[] { 2, 3 })]
    [DatabaseLines(null, 2, new long[] { 1, 2 })]
    [DatabaseLines(1, 2, new long[] { 2 })]
    [DatabaseLines(1, 1, new long[] { })]
    [DatabaseLines(null, null, new long[] { 1, 2, 3 })]
    public async Task ReadAsync_TimeInterval_IncludesItsStartAndExcludesItsEnd(
        int databaseLevel,
        int efLevel,
        int? fromHour,
        int? untilHour,
        long[] expected
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var id = await CreateHourlyRevisionsAsync(rig);

        // Act
        var page = await rig
            .Journal(rig.Store(), new AuditPolicy())
            .ReadAsync(
                ScimJournalValues.AuditScope,
                "User",
                id,
                0,
                10,
                Hour(fromHour),
                Hour(untilHour),
                TestCancellationToken);

        // Assert
        Assert.Equal(
            expected,
            page
                .Entries
                .Select(entry => entry.Revision)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_ReversedTimeInterval_IsRefused(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var id = await CreateHourlyRevisionsAsync(rig);
        var journal = rig.Journal(rig.Store(), new AuditPolicy());

        // Act
        var error = await Record.ExceptionAsync(() => journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            id,
            0,
            10,
            Hour(2),
            Hour(1),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            "until",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    private static DateTimeOffset? Hour(
        int? hour
    ) => hour is { } value
        ? DateTimeOffset.UnixEpoch.AddHours(value)
        : null;

    /// <summary>Creates a user and changes it twice, with one hour between the three revisions.</summary>
    private static async Task<string> CreateHourlyRevisionsAsync(
        JournalRig rig
    )
    {
        var store = rig.Store();
        var user = await store.CreateUserAsync(
            ScimJournalValues.AuditScope,
            new ScimUserCreate("hourly"),
            TestCancellationToken);

        foreach (var name in new[] { "second", "third" })
        {
            rig.Clock.Advance(TimeSpan.FromHours(1));
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { UserType.BaseSchema.Id },
                        userName = "hourly",
                        displayName = name,
                    }),
                UserType);

            await store.ReplaceAsync(
                ScimJournalValues.AuditScope,
                UserType,
                user.Id,
                input,
                null,
                TestCancellationToken);
        }

        return user.Id;
    }
}
