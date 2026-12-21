namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ListSelectorWithoutAuthority_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);

        // Act
        var error = await lab.TryPatchAsync(lab.Scope, ListLab.Update);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AuthorizedListSelector_AdvancesTheRevisionAndHidesTheRoutes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        lab.Allow();

        // Act
        var changed = await lab.PatchAsync(lab.Restricted, ListLab.Update);

        // Assert
        Assert.Equal(lab.Created.Revision + 1, changed.Revision);
        Assert.False(changed.Resource.TryGetProperty("routes", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RouteRenamedAndSelectedByItsNewValue_AdvancesTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        var changed = await lab.ArrangeChangedAsync();

        // Act
        var renamed = await lab.PatchAsync(lab.Restricted, ListLab.Rename);

        // Assert
        Assert.Equal(changed.Revision + 1, renamed.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RouteRenamedAndSelectedByItsNewValue_KeepsTheOrderAndTheHiddenMemos(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeChangedAsync();

        // Act
        await lab.PatchAsync(lab.Restricted, ListLab.Rename);

        // Assert
        using var state = await lab.ReadEnvelopeAsync();
        Assert.Equal(
            [("A", "key-1", "secret-home"), ("confirmed", "key-3", "secret-work")],
            ListLab.Routes(state.RootElement.GetProperty("/routes")));
    }

    [Theory]
    [DatabaseLines("secret-work", false)]
    [DatabaseLines("secret-work", true)]
    [DatabaseLines("missing", false)]
    [DatabaseLines("missing", true)]
    public async Task PatchAsync_SelectorComparingAHiddenMemo_Returns403WithoutTheComparedValue(
        int databaseLevel,
        int efLevel,
        string value,
        bool restricted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeRenamedAsync();
        var actor = new Dictionary<bool, ScimProvisioningScope>
        {
            [false] = lab.Scope,
            [true] = lab.Restricted,
        }[restricted];

        var compare = $$"""{"op":"replace","path":"routes[memo eq \"{{value}}\"].label","value":"forbidden"}""";

        // Act
        var error = await lab.TryPatchAsync(actor, compare);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, rejected.Status);
        Assert.DoesNotContain(value, rejected.Message, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RouteRemovalWithoutTheRightToWriteItsMemo_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        var error = await lab.TryPatchAsync(lab.Restricted, ListLab.RemoveWork);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ExplicitMemoWriteWithoutTheRight_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        var error = await lab.TryPatchAsync(lab.Restricted, ListLab.WriteMemo);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SelectorWithoutATarget_Returns400NoTarget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        var error = await lab.TryPatchAsync(lab.Restricted, ListLab.NoTarget);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "noTarget"), (rejected.Status, rejected.ScimType));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RejectedListPatches_KeepTheEnvelopeAndTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        var renamed = await lab.ArrangeRenamedAsync();
        var envelope = await lab.ReadEnvelopeBytesAsync();

        // Act
        // WHY: Every rejected patch must leave the same stored state, so they run in sequence against one asset.
        await lab.TryPatchAsync(lab.Scope, ListLab.CompareMemo);
        await lab.TryPatchAsync(lab.Restricted, ListLab.RemoveWork);
        await lab.TryPatchAsync(lab.Restricted, ListLab.WriteMemo);
        await lab.TryPatchAsync(lab.Restricted, ListLab.NoTarget);

        // Assert
        Assert.Equal(envelope, await lab.ReadEnvelopeBytesAsync());
        Assert.Equal(renamed.Revision, await lab.ReadRevisionAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RouteRemovedBeforeASelectorOnALaterRoute_AdvancesTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        var renamed = await lab.ArrangeRenamedAsync();

        // Act
        var removed = await lab.PatchAsync(lab.Scope, ListLab.RemoveHome);

        // Assert
        Assert.Equal(renamed.Revision + 1, removed.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RouteRemovedBeforeASelectorOnALaterRoute_KeepsTheSurvivorWithItsMemo(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        await lab.PatchAsync(lab.Scope, ListLab.RemoveHome);

        // Assert
        using var final = await lab.ReadEnvelopeAsync();
        Assert.Equal([("surviving", "key-3", "secret-work")], ListLab.Routes(final.RootElement.GetProperty("/routes")));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AcceptedListPatches_JournalOneEntryEach(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        await lab.PatchAsync(lab.Scope, ListLab.RemoveHome);

        // Assert
        Assert.Equal(4, await lab.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PrivateChildSelectorWithoutAuthority_Returns403WithoutTheComparedValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);

        // Act
        var error = await lab.TryPatchAsync(lab.Scope, ListLab.PrivateChild);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, rejected.Status);
        Assert.DoesNotContain("private-b", rejected.Message, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PrivateChildSelectorAfterAShiftingRemoval_ChangesTheShiftedOffice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        lab.Allow();

        // Act
        var shifted = await lab.PatchAsync(lab.Scope, ListLab.RemoveWest + "," + ListLab.PrivateChild);

        // Assert
        var office = Assert.Single(
            shifted
                .Resource
                .GetProperty("offices")
                .EnumerateArray());

        Assert.Equal(
            "east",
            office
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "matched",
            office
                .GetProperty("label")
                .GetString());

        Assert.False(office.TryGetProperty("internalKey", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_PrivateChildSelectorAfterAShiftingRemoval_CompactsTheStoredPrivateChildren(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        lab.Allow();

        // Act
        await lab.PatchAsync(lab.Scope, ListLab.RemoveWest + "," + ListLab.PrivateChild);

        // Assert
        using var compact = await lab.ReadEnvelopeAsync();
        Assert.Equal(
            "private-b",
            compact
                .RootElement
                .GetProperty("/offices/0/internalKey")
                .GetString());

        Assert.False(compact.RootElement.TryGetProperty("/offices/1/internalKey", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AuthorityRevokedBeforeCommit_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        await lab.ArrangeShiftedAsync();
        lab.RevokeBeforeCommit();

        // Act
        var error = await lab.TryPatchAsync(lab.Scope, ListLab.Revoked);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AuthorityRevokedBeforeCommit_KeepsTheRevisionAndTheJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ListLab.StartAsync(DemoOptions(database), cancellationToken);
        var shifted = await lab.ArrangeShiftedAsync();
        lab.RevokeBeforeCommit();

        // Act
        await lab.TryPatchAsync(lab.Scope, ListLab.Revoked);

        // Assert
        Assert.Null(lab.AllowedId);
        Assert.Equal(shifted.Revision, await lab.ReadRevisionAsync());
        Assert.Equal(2, await lab.CountJournalAsync());
    }
}
