namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_TrackedRowOfAnyMappedScimEntity_IsRejected(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        var types = rig
            .Db
            .Model
            .GetEntityTypes()
            .Where(type => type.ClrType.Assembly == typeof(ScimUser).Assembly && !type.IsOwned())
            .ToArray();

        // Act
        var accepted = new List<string>();
        foreach (var type in types)
        {
            foreach (var state in new[] { EntityState.Added, EntityState.Modified, EntityState.Deleted })
            {
                Track(rig.Db, type, state);
                var error = await Record.ExceptionAsync(() => rig.Db.SaveChangesAsync(TestCancellationToken));
                if (error is not InvalidOperationException)
                {
                    accepted.Add($"{type.ClrType.Name} {state}: {error?.GetType().Name}");
                }

                rig.Db.ChangeTracker.Clear();
            }
        }

        // Assert
        Assert.Contains(types, type => type.ClrType == typeof(ScimIdempotencyReservation));
        Assert.Contains(types, type => type.ClrType == typeof(ScimCoordinationLock));
        Assert.Empty(accepted);
    }

    [Theory]
    [DatabaseLines(typeof(ScimAdmissionState))]
    [DatabaseLines(typeof(ScimSearchRateState))]
    [DatabaseLines(typeof(ScimCursorReference))]
    public async Task SaveChangesAsync_TrackedCoordinatorRow_ThrowsAndWritesNothing(
        int databaseLevel,
        int efLevel,
        Type row
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        Track(rig.Db, rig.Db.Model.RequiredEntityType(row), EntityState.Added);
        rig.Db.Users.Add(new LocalUser { Name = "local" });

        // Act
        var error = await Record.ExceptionAsync(() => rig.Db.SaveChangesAsync(TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        rig.Db.ChangeTracker.Clear();
        Assert.False(await rig.Db.Users.AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(EntityState.Modified)]
    [DatabaseLines(EntityState.Deleted)]
    public async Task SaveChangesAsync_ChangedJournalRow_ThrowsAndKeepsTheStoredRow(
        int databaseLevel,
        int efLevel,
        EntityState state
    )
    {
        // Arrange
        await using var rig = await HostRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.Store.CreateUserAsync(EfScimStoreValues.Scope, new ScimUserCreate("journal"), TestCancellationToken);

        rig.Db.ChangeTracker.Clear();
        var row = await rig
            .Db
            .Set<ScimJournalEntry>()
            .SingleAsync(TestCancellationToken);

        var before = Values(rig.Db.Entry(row));
        rig.Db.Entry(row)
            .State = state;

        // Act
        var error = await Record.ExceptionAsync(() => rig.Db.SaveChangesAsync(TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        rig.Db.ChangeTracker.Clear();
        var stored = await rig
            .Db
            .Set<ScimJournalEntry>()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(before, Values(rig.Db.Entry(stored)));
    }

    /// <summary>Tracks an empty row of any library type, which only has the key values that EF Core requires.</summary>
    private static void Track(
        DbContext db,
        IEntityType type,
        EntityState state
    )
    {
        var entry = db.Entry(RuntimeHelpers.GetUninitializedObject(type.ClrType));
        foreach (var property in type
            .GetProperties()
            .Where(property => property.IsKey()))
        {
            var clr = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            entry.Property(property.Name)
                .CurrentValue = clr == typeof(string)
                ? "key"
                : clr == typeof(byte[])
                    ? new byte[] { 1 }
                    : clr == typeof(Guid)
                        ? Guid.NewGuid()
                        : Convert.ChangeType(1, clr, CultureInfo.InvariantCulture);
        }

        entry.State = state;
    }

    private static string[] Values(
        EntityEntry entry
    ) => entry
        .Properties
        .Select(property => property.Metadata.Name + "=" + JsonSerializer.Serialize(property.CurrentValue))
        .ToArray();
}
