using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountVariantRulesSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, "null")]
    [DatabaseLines(true, "\"manual\"")]
    public async Task ReconcileAsync_ClearedOnReleaseFieldLosesItsOwner_ClearsItBelowAnOverride(
        int databaseLevel,
        int efLevel,
        bool overridden,
        string effective
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1), Profile(1, clearOnRelease: true));
        await CreateWithProfileAsync(first);
        if (overridden)
        {
            await OverrideFieldAsync(first, "Title", "\"manual\"");
        }

        var second = await lab.OpenAsync(
            Policy(2),
            Profile(2, clearOnRelease: true, released: nameof(ScimLabAccount.Title)));

        // Act
        await second.ReconcileAsync();

        // Assert
        var field = await FieldAsync(second, "Title");
        Assert.False(field.Managed);
        Assert.Equal(effective, field.Effective?.GetRawText() ?? "null");
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    public async Task ReconcileAsync_FieldReleasedAndResumed_FollowsTheCurrentSourceValue(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        var user = await CreateWithProfileAsync(first);
        var released = await lab.OpenAsync(Policy(2), Profile(2, released: nameof(ScimLabAccount.Title)));
        await released.ReconcileAsync();
        await TitleAsync(released, user, "later");
        var during = await TitleColumnAsync(lab);
        var resumed = await lab.OpenAsync(Policy(3), Profile(3));

        // Act
        await resumed.ReconcileAsync();

        // Assert
        Assert.NotEqual("later", during);
        Assert.Equal("later", await TitleColumnAsync(lab));
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.SharedTransaction)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task ReconcileAsync_ConverterChanged_ConvertsTheStoredValueWithoutAWrite(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        await CreateWithProfileAsync(first);
        await first.DeliverAsync();
        var second = await lab.OpenAsync(Policy(2), Profile(2, text => text.ToUpperInvariant()));

        // Act
        await second.ReconcileAsync();

        // Assert
        Assert.Equal("\"SOURCE\"", (await FieldAsync(second, "Title")).Effective?.GetRawText());
        Assert.Equal(
            1,
            await lab.ReadAsync(db => db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_AttributeMovedToAnotherField_FillsItWithoutTouchingALocalOverride(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.AddAccountAsync("second");
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        await CreateWithProfileAsync(first);
        await OverrideFieldAsync(first, "Score", "3");
        var second = await lab.OpenAsync(Policy(2), Profile(2, titleField: nameof(ScimLabAccount.Note)));

        // Act
        await second.ReconcileAsync();

        // Assert
        var account =
            await lab.ReadAsync(db => db.Accounts.SingleAsync(row => row.Key == "main", TestCancellationToken));

        Assert.Equal(("source", 3), (account.Note, account.Score));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_NewValueViolatesATargetRule_ReportsItAndKeepsTheGeneration(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        var user = await CreateWithProfileAsync(first);
        var second = await lab.OpenAsync(
            Policy(2),
            Profile(2, _ => throw new FormatException("The title has no valid code.")));

        // Act
        var error = await Record.ExceptionAsync(() => second.ReconcileAsync());

        // Assert
        Assert.NotNull(error);
        var fresh = await lab.OpenAsync(Policy(1), Profile(1));
        Assert.Equal(1, (await fresh.InspectAsync(Hr, user)).Generation);
        Assert.Equal("source", await TitleColumnAsync(lab));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_TargetWriteFailsOnAUniqueValue_RollsBackEveryField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        var user = await CreateWithProfileAsync(first);
        await GrantLocallyAsync(lab, "taken");
        lab.Host.Applying = GrantTheTakenRight;
        var second = await lab.OpenAsync(Policy(2), Profile(2, text => text.ToUpperInvariant()));

        // Act
        var error = await Record.ExceptionAsync(() => second.ReconcileAsync());

        // Assert
        Assert.NotNull(error);
        lab.Host.Applying = null;
        var fresh = await lab.OpenAsync(Policy(1), Profile(1));
        Assert.Equal(1, (await fresh.InspectAsync(Hr, user)).Generation);
        Assert.Equal("source", await TitleColumnAsync(lab));
    }

    /// <summary>Repeats a grant that exists, so the change that contains it fails on the unique key.</summary>
    /// <remarks>
    ///     The change itself writes the grant. A second connection would wait on SQLite for the write lock that the
    ///     change holds, and the change would wait for that connection.
    /// </remarks>
    private static Task GrantTheTakenRight(
        ScimAccountLabDb db
    )
    {
        db.Grants.Add(
            new ScimLabGrant
            {
                Account = "main",
                Right = "taken",
                Local = true,
            });

        return Task.CompletedTask;
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_CopyOfAnOldProfileMessageAfterARelease_IsSkippedByItsSequence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, ScimAccountVariant.Durable);
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        await CreateWithProfileAsync(first);
        await first.DeliverAsync();
        var second = await lab.OpenAsync(Policy(2), Profile(2, released: nameof(ScimLabAccount.Title)));
        await second.ReconcileAsync();
        await second.ActivateDeliveryAsync(1);

        // Act
        await second.DeliverAsync();

        // Assert
        var (old, current) = (lab.Recipient.Received[0].Operation, lab.Recipient.Received[^1].Operation);
        Assert.Equal((1L, 2L), (old.Generation, current.Generation));
        Assert.Equal(old.ResourceId, current.ResourceId);
        Assert.True(old.Sequence < current.Sequence);
        Assert.False((await FieldAsync(second, "Title")).Managed);
    }

    private static async Task<ScimProfileFieldEffect> FieldAsync(
        ScimAccountLabRun run,
        string destination
    ) => await run.Admin.InspectProfileAsync(Hr, "app", Main, destination, TestCancellationToken)
        ?? throw new InvalidOperationException("The account has no such profile field.");

    private static Task<string?> TitleColumnAsync(
        ScimAccountLab lab
    ) => lab.ReadAsync(db => db
        .Accounts
        .Where(row => row.Key == "main")
        .Select(row => row.Title)
        .SingleAsync(TestCancellationToken));

    private static Task<ScimResourceSnapshot> TitleAsync(
        ScimAccountLabRun run,
        string user,
        string title
    ) => run.ReplaceAsync(
        Hr,
        ScimIdentityResourceTypes.User,
        user,
        new JsonObject
        {
            ["userName"] = "one",
            ["active"] = true,
            ["title"] = title,
            ["nickName"] = "nick",
        });
}
