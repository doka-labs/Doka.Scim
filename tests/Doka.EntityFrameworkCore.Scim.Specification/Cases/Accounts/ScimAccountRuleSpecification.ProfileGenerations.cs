using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_ConverterReplaced_WritesTheNewFormWithoutAScimChange(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), NameProfile());
        await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SettleAsync();
        var journal = await line.CountJournalAsync();
        await line.RegisterAsync(Policy(generation: 2), UpperCaseProfile(2));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.Equal("SOURCE", (await line.ReadAsync()).Name);
        Assert.Equal(journal, await line.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_ConverterReplacedUnderAnOverride_KeepsTheOverride(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), NameProfile());
        await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.OverrideFieldAsync(NameOverride("manual"));
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2), UpperCaseProfile(2));

        // Act
        await line.ReconcileAsync();

        // Assert
        Assert.Equal("manual", (await line.ReadAsync()).Name);
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReconcileAsync_ProfileCorrectedAfterAPartialChange_UsesTheCurrentSourceValues(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.CreateUserAsync(Hr, true, Bob, "other");
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2), UpperCaseProfile(2));
        await line.ReconcileAsync();
        await line.SetActiveAsync(Hr, user, true, "second");
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 3), NameProfile(generation: 3));

        // Act
        // WHY: One change of the rule covers every account of the target, and each account needs its own call.
        await line.ReconcileAsync();
        await line.ReconcileAsync(Bob);

        // Assert
        Assert.Equal("second", (await line.ReadAsync()).Name);
        Assert.Equal("other", (await line.ReadAsync(Bob)).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_SourceNameChangesAtTheSameTime_EndsWithTheNewName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.RegisterAsync(Policy(generation: 2), UpperCaseProfile(2));
        Func<EfScimStore<AppDb>, Task> write = store => ReplaceAsync(
            store,
            Hr,
            ScimIdentityResourceTypes.User,
            user,
            User("user", true, "second"));

        var other = line.StoreBesideTheNextEffect(write);

        // Act
        await line.WithRetryAsync(() => line.ReconcileAsync());
        await line.FinishBesideReconciliationAsync(other, write);

        // Assert
        Assert.Equal("SECOND", (await line.ReadAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_NameOfTheEarlierGenerationReplayed_KeepsTheNewForm(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, ScimAccountPath.Durable);
        await line.RegisterAsync(Policy(), NameProfile());
        await line.CreateUserAsync(Hr, true, displayName: "source");
        await line.SettleAsync();
        await line.RegisterAsync(Policy(generation: 2), UpperCaseProfile(2));
        await line.ReconcileAsync();
        await line.SettleAsync();

        // Act
        await line.Receiver.ReplayAsync(0);

        // Assert
        Assert.Equal("SOURCE", (await line.ReadUnsettledAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task SetProfileOverrideAsync_SensitiveValue_StaysOutOfTheUserTheJournalAndTheLog(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");

        // Act
        await line.OverrideFieldAsync(NameOverride("confidential-value"));

        // Assert
        Assert.Equal("confidential-value", (await line.ReadAsync()).Name);
        Assert.DoesNotContain("confidential-value", await line.ReadUserTextAsync(Hr, user), StringComparison.Ordinal);
        Assert.DoesNotContain("confidential-value", await line.ReadJournalTextAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain(line.Log, entry => entry.Contains("confidential-value", StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task SetProfileOverrideAsync_ReleasedAfterTheSourceClearedItsValue_RestoresNoFormerValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "former");
        await line.OverrideFieldAsync(NameOverride("manual"));
        await line.SetActiveAsync(Hr, user, true);

        // Act
        await line.OverrideFieldAsync(default);

        // Assert
        Assert.Null((await line.ReadAsync()).Name);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_SourceDeletedAfterTheAcceptance_NamesTheReasonAndRestoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy(), NameProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "former");
        await line.DetachAsync(Hr, user);
        await line.ChangeLocallyAsync(account => account.Name = null);
        var target = await line.ResumptionAsync(Hr, user);
        var operation = await line.AcceptAsync(Hr, target);
        await line.DeleteUserAsync(Hr, user);
        var journal = await line.CountJournalAsync();
        var revision = await line.TargetRevisionAsync(Alice);

        // Act
        var progress = await line.AdvanceAsync(Hr, operation, target);

        // Assert
        Assert.Equal("source-deleted", progress.Blocker);
        Assert.Null((await line.ReadAsync()).Name);
        Assert.Equal(journal, await line.CountJournalAsync());
        Assert.Equal(revision, await line.TargetRevisionAsync(Alice));
    }

    [Theory]
    [DatabaseLines]
    public async Task SetProfileOverrideAsync_ManagedMarker_StaysOutOfTheUserAndTheJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel);
        await line.RegisterAsync(Policy(), MarkerProfile());
        var user = await line.CreateUserAsync(Hr, true, displayName: "source");
        var journal = await line.CountJournalAsync();
        var stored = await line.ReadUserTextAsync(Hr, user);

        // Act
        await line.OverrideFieldAsync(
            new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement(true)),
            nameof(AppAccount.Marker));

        // Assert
        Assert.True((await line.ReadAsync()).Marker);
        Assert.Equal(stored, await line.ReadUserTextAsync(Hr, user));
        Assert.Equal(journal, await line.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines(ScimAccountPath.SameContext)]
    [DatabaseLines(ScimAccountPath.SharedConnection)]
    [DatabaseLines(ScimAccountPath.Durable)]
    public async Task ReplaceAsync_LaterMappingRefusesTheConvertedChange_KeepsTheUserTheAccountAndTheJournal(
        int databaseLevel,
        int efLevel,
        ScimAccountPath path
    )
    {
        // Arrange
        await using var line = await StartAsync(databaseLevel, efLevel, path);
        var refusal = new RefusingMapping();
        await line.RegisterAsync(Policy(), UpperCaseProfile(1), mapping: refusal);
        var user = await line.CreateUserAsync(Hr, true, displayName: "first");
        await line.SettleAsync();
        var journal = await line.CountJournalAsync();
        refusal.Refuses = true;

        // Act
        var error = await Record.ExceptionAsync(() => line.SetActiveAsync(Hr, user, true, "second"));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await line.RestartAsync();
        Assert.Contains("first", await line.ReadUserTextAsync(Hr, user), StringComparison.Ordinal);
        Assert.Equal("FIRST", (await line.ReadAsync()).Name);
        Assert.Equal(journal, await line.CountJournalAsync());
    }

    /// <summary>Writes the display name in capital letters.</summary>
    private static ScimManagedProfile<AppAccount> UpperCaseProfile(
        long generation
    ) => new(
        "tenant",
        "app",
        generation,
        new ScimProfileMap<AppAccount>(
                ScimIdentityResourceTypes.User,
                "profile",
                generation.ToString(CultureInfo.InvariantCulture))
            .Convert(
                "displayName",
                row => row.Name,
                value => value
                    .GetString()
                    ?.ToUpperInvariant())
            .Compile(),
        [new ScimProfileOwner(nameof(AppAccount.Name), ["hr"])]);

    /// <summary>Marks every account whose user carries a nickname.</summary>
    private static ScimManagedProfile<AppAccount> MarkerProfile() => new(
        "tenant",
        "app",
        1,
        new ScimProfileMap<AppAccount>(ScimIdentityResourceTypes.User, "profile", "1")
            .Convert("nickName", row => row.Marker, _ => true, keepOnRemoval: true)
            .Compile(),
        [new ScimProfileOwner(nameof(AppAccount.Marker), ["hr"])]);

    /// <summary>Refuses a change after the account mapping has converted its values.</summary>
    private sealed class RefusingMapping : IScimResourceMapping<AppDb>
    {
        internal bool Refuses { get; set; }

        public Task StageAsync(
            AppDb context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        ) => Refuses
            ? throw new InvalidOperationException("The later mapping refuses the change.")
            : Task.CompletedTask;
    }
}
