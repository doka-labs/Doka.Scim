using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimResourceServiceSpecification<TServer>
{
    private const string LabelPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"label","value":"third"}]}
        """;

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_FromAnotherContext_ReturnsTheCreatedResourceUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await CreateNotedBadgeAsync(lab);
        await using var second = lab.NewContext();

        // Act
        var roundTrip = await CreateStore(second)
            .GetAsync(
                ScimResourceServiceValues.Shared.Scope,
                ScimResourceServiceValues.Shared.Type,
                Id(created),
                TestCancellationToken);

        // Assert
        Assert.NotNull(roundTrip);
        Assert.True(JsonElement.DeepEquals(created.Resource, roundTrip.Resource));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_CustomResourceFromAnotherSource_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await CreateNotedBadgeAsync(lab);
        await using var second = lab.NewContext();
        var other = new ScimProvisioningScope("tenant", "other", "actor");

        // Act
        var found = await CreateStore(second)
            .GetAsync(other, ScimResourceServiceValues.Shared.Type, Id(created), TestCancellationToken);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_FieldOmittedWithoutItsWriteRight_KeepsItsStoredValueAtRevisionTwo(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = Id(await CreateNotedBadgeAsync(lab));
        await using var second = lab.NewContext();
        var store = CreateStore(second);

        // Act
        var replaced = await store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope.WithWritePolicy((_, field) => field != "notes"),
            ScimResourceServiceValues.Shared.Type,
            id,
            Input("""{"schemas":["urn:example:Badge"],"label":"second"}"""),
            null,
            TestCancellationToken);

        // Assert
        Assert.NotNull(replaced);
        Assert.Equal(2, replaced.Revision);
        Assert.Equal(
            ["one", "two"],
            replaced
                .Resource
                .GetProperty("notes")
                .EnumerateArray()
                .Select(note => note.GetString())
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_FieldOmittedWithItsWriteRight_RemovesItAtRevisionTwo(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = Id(await CreateNotedBadgeAsync(lab));
        await using var second = lab.NewContext();

        // Act
        var replaced = await CreateStore(second)
            .ReplaceAsync(
                ScimResourceServiceValues.Shared.Scope,
                ScimResourceServiceValues.Shared.Type,
                id,
                Input("""{"schemas":["urn:example:Badge"],"label":"second"}"""),
                null,
                TestCancellationToken);

        // Assert
        Assert.Equal(2, replaced.Revision);
        Assert.False(replaced.Resource.TryGetProperty("notes", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ReplaceLabel_ChangesItAtRevisionThree(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = Id(await CreateNotedBadgeAsync(lab));
        await using var second = lab.NewContext();
        var store = CreateStore(second);
        await ReplaceNotedBadgeAsync(store, id);

        // Act
        var patched = await store.PatchAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            LabelOperations(),
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(3, patched.Revision);
        Assert.Equal(
            "third",
            patched
                .Resource
                .GetProperty("label")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RepeatedWithoutAChange_ReturnsTheSameResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = Id(await CreateNotedBadgeAsync(lab));
        await using var second = lab.NewContext();
        var store = CreateStore(second);
        await ReplaceNotedBadgeAsync(store, id);
        var patched = await store.PatchAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            LabelOperations(),
            null,
            TestCancellationToken);

        // Act
        var unchanged = await store.PatchAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            LabelOperations(),
            null,
            TestCancellationToken);

        // Assert
        Assert.True(JsonElement.DeepEquals(unchanged.Resource, patched.Resource));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_PreconditionOnAnOlderRevision_Returns412(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await CreateNotedBadgeAsync(lab);
        var id = Id(created);
        await using var second = lab.NewContext();
        var store = CreateStore(second);
        await ArrangePatchedBadgeAsync(store, id);

        // Act
        var error = await Record.ExceptionAsync(() => store.DeleteAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            snapshot => RejectOtherRevision(snapshot, created.Revision),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_CurrentCustomResource_RemovesItAndKeepsItsReservationAndJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await CreateNotedBadgeAsync(lab);
        var id = Id(created);
        await using var second = lab.NewContext();
        var store = CreateStore(second);
        await ArrangePatchedBadgeAsync(store, id);
        await RequireFailureAsync(() => store.DeleteAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            snapshot => RejectOtherRevision(snapshot, created.Revision),
            TestCancellationToken));

        // Act
        await store.DeleteAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            null,
            TestCancellationToken);

        // Assert
        Assert.Null(
            await store.GetAsync(
                ScimResourceServiceValues.Shared.Scope,
                ScimResourceServiceValues.Shared.Type,
                id,
                TestCancellationToken));

        Assert.Equal(
            1,
            await second
                .Set<ScimIdentityReservation>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            ["create", "replace", "patch", "delete"],
            await second
                .Set<ScimJournalEntry>()
                .OrderBy(row => row.Revision)
                .Select(row => row.Operation)
                .ToArrayAsync(TestCancellationToken));

        Assert.Empty(
            await second
                .Set<ScimAttributeRecord>()
                .ToListAsync(TestCancellationToken));
    }

    private static ImmutableArray<ScimPatchOperation> LabelOperations() => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(LabelPatch),
        ScimResourceServiceValues.Shared.Type);

    private static void RejectOtherRevision(
        ScimResourceSnapshot snapshot,
        long revision
    )
    {
        if (snapshot.Revision != revision)
        {
            throw new ScimProtocolException(412, null, "Stale revision.");
        }
    }

    private static Task<ScimResourceSnapshot> CreateNotedBadgeAsync(
        ServiceLab lab
    ) => lab.Store.CreateAsync(
        ScimResourceServiceValues.Shared.Scope,
        ScimResourceServiceValues.Shared.Type,
        Input("""{"schemas":["urn:example:Badge"],"label":"first","notes":["one","two"]}"""),
        TestCancellationToken);

    private static async Task ReplaceNotedBadgeAsync(
        EfScimStore<Host> store,
        string id
    )
    {
        var replaced = await store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            Input("""{"schemas":["urn:example:Badge"],"label":"second"}"""),
            null,
            TestCancellationToken);

        RequireOutcome(2L, replaced.Revision);
    }

    /// <summary>Replaces the noted badge, patches its label and repeats the patch without a change.</summary>
    private static async Task ArrangePatchedBadgeAsync(
        EfScimStore<Host> store,
        string id
    )
    {
        await ReplaceNotedBadgeAsync(store, id);
        var patched = await store.PatchAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            LabelOperations(),
            null,
            TestCancellationToken);

        RequireOutcome(3L, patched.Revision);
        await store.PatchAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            LabelOperations(),
            null,
            TestCancellationToken);
    }
}
