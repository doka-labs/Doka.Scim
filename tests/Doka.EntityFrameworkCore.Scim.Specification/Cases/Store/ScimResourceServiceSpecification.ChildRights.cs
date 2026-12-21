using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimResourceServiceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ValuesSwappedBetweenListOwnersWithoutTheCostCodeRight_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TypedLedger,
            Ledger("a", 10, "b", 20),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.ReplaceAsync(
            ScimResourceServiceValues.EntryValueWriter,
            ScimResourceServiceValues.TypedLedger,
            Id(created),
            Ledger("b", 10, "a", 20),
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_CostCodeMovedToANewListOwnerWithoutItsRight_Returns403AndKeepsTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TypedLedger,
            Ledger("a", 10, "b", 20),
            TestCancellationToken);

        var id = Id(created);
        await RequireFailureAsync(() => lab.Store.ReplaceAsync(
            ScimResourceServiceValues.EntryValueWriter,
            ScimResourceServiceValues.TypedLedger,
            id,
            Ledger("b", 10, "a", 20),
            null,
            TestCancellationToken));

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.ReplaceAsync(
            ScimResourceServiceValues.EntryValueWriter,
            ScimResourceServiceValues.TypedLedger,
            id,
            Ledger("c", 10, "b", 20),
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var current = await lab.Store.GetAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TypedLedger,
            id,
            TestCancellationToken);

        Assert.NotNull(current);
        Assert.Equal(created.Revision, current.Revision);
        Assert.True(JsonElement.DeepEquals(created.Resource, current.Resource));
        Assert.Equal(
            1,
            await lab
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ListReorderedWithItsCostCodes_KeepsEachCostCodeWithItsOwner(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TypedLedger,
            Ledger("a", 10, "b", 20),
            TestCancellationToken);

        // Act
        var reordered = await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.EntryValueWriter,
            ScimResourceServiceValues.TypedLedger,
            Id(created),
            Ledger("b", 20, "a", 10),
            null,
            TestCancellationToken);

        // Assert
        var values = reordered
            .Resource
            .GetProperty("entries")
            .EnumerateArray()
            .ToDictionary(
                row => row
                        .GetProperty("value")
                        .GetString()
                    ?? "",
                row => row
                    .GetProperty("costCode")
                    .GetInt32());

        Assert.Equal(10, values["a"]);
        Assert.Equal(20, values["b"]);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RenameOfASelectedUnkeyedElement_KeepsEachCostCodeInPlace(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateLabeledLedgerAsync(lab);

        // Act
        var updated = await lab.Store.PatchAsync(
            ScimResourceServiceValues.EntryLabelWriter,
            ScimResourceServiceValues.LabeledLedger,
            id,
            LedgerPatch("""[{"op":"replace","path":"entries[label eq \"A\"].label","value":"B"}]"""),
            null,
            TestCancellationToken);

        // Assert
        var entries = updated.Resource.GetProperty("entries");
        Assert.All(
            entries.EnumerateArray(),
            entry => Assert.Equal(
                "B",
                entry
                    .GetProperty("label")
                    .GetString()));

        Assert.Equal(
            10,
            entries[0]
                .GetProperty("costCode")
                .GetInt32());

        Assert.Equal(
            20,
            entries[1]
                .GetProperty("costCode")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RemoveSelectedByAFieldWithoutItsWriteRight_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateLabeledLedgerAsync(lab);
        await RenameLedgerEntryAsync(lab, id);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.PatchAsync(
            ScimResourceServiceValues.EntryLabelWriter,
            ScimResourceServiceValues.LabeledLedger,
            id,
            LedgerPatch("""[{"op":"remove","path":"entries[costCode eq 10]"}]"""),
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AddingAnElementWithAFieldWithoutItsWriteRight_Returns403AndKeepsTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateLabeledLedgerAsync(lab);
        var updated = await RenameLedgerEntryAsync(lab, id);
        await RequireFailureAsync(() => lab.Store.PatchAsync(
            ScimResourceServiceValues.EntryLabelWriter,
            ScimResourceServiceValues.LabeledLedger,
            id,
            LedgerPatch("""[{"op":"remove","path":"entries[costCode eq 10]"}]"""),
            null,
            TestCancellationToken));

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.PatchAsync(
            ScimResourceServiceValues.EntryLabelWriter,
            ScimResourceServiceValues.LabeledLedger,
            id,
            LedgerPatch("""[{"op":"add","path":"entries","value":[{"label":"C","costCode":10}]}]"""),
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var last = await lab.Store.GetAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.LabeledLedger,
            id,
            TestCancellationToken);

        Assert.NotNull(last);
        Assert.Equal(updated.Revision, last.Revision);
    }

    private static ScimResourceInput Ledger(
        string first,
        int firstCost,
        string last,
        int lastCost
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimResourceServiceValues.TypedLedger.BaseSchema.Id },
                entries = new[]
                {
                    new
                    {
                        value = first,
                        type = "primary",
                        costCode = firstCost,
                    },
                    new
                    {
                        value = last,
                        type = "primary",
                        costCode = lastCost,
                    },
                },
            }),
        ScimResourceServiceValues.TypedLedger);

    private static ImmutableArray<ScimPatchOperation> LedgerPatch(
        string operations
    ) => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":""" + operations + "}"),
        ScimResourceServiceValues.LabeledLedger);

    private static async Task<string> CreateLabeledLedgerAsync(
        ServiceLab lab
    )
    {
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.LabeledLedger,
            ScimResourceInputValidator.Parse(
                ("""{"schemas":["urn:example:Ledger"],"entries":[{"label":"A","costCode":10},"""u8
                    + """{"label":"B","costCode":20}]}"""u8).ToArray(),
                ScimResourceServiceValues.LabeledLedger),
            TestCancellationToken);

        return Id(created);
    }

    private static Task<ScimResourceSnapshot> RenameLedgerEntryAsync(
        ServiceLab lab,
        string id
    ) => lab.Store.PatchAsync(
        ScimResourceServiceValues.EntryLabelWriter,
        ScimResourceServiceValues.LabeledLedger,
        id,
        LedgerPatch("""[{"op":"replace","path":"entries[label eq \"A\"].label","value":"B"}]"""),
        null,
        TestCancellationToken);
}
