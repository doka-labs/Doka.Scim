namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     One restricting foreign key of the host model that points at a row an ownership host staged for deletion.
/// </summary>
internal sealed class ScimOwnedDeletionRestriction
{
    private static readonly MethodInfo s_count =
        typeof(ScimOwnedDeletionRestriction).GetMethod(nameof(CountAsync), BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("The restriction declares its count query.");

    private static readonly MethodInfo s_column = typeof(EF).GetMethod(nameof(EF.Property))
        ?? throw new InvalidOperationException("EF Core declares EF.Property.");

    private readonly IForeignKey _foreignKey;
    private readonly Func<DbConnection, DbContext>? _reader;
    private readonly int _resolved;
    private readonly object?[] _values;

    private ScimOwnedDeletionRestriction(
        IForeignKey foreignKey,
        object?[] values,
        int resolved,
        Func<DbConnection, DbContext>? reader
    )
    {
        _foreignKey = foreignKey;
        _values = values;
        _resolved = resolved;
        _reader = reader;
    }

    internal static ScimProtocolException Rejected() => new(
        ScimHttpStatusCodes.Conflict,
        null,
        "The host could not establish exclusive ownership and safe account deletion.");

    internal static HashSet<object> Deleted(
        DbContext db
    ) => db
        .ChangeTracker
        .Entries()
        .Where(entry => entry.State == EntityState.Deleted)
        .Select(entry => entry.Entity)
        .ToHashSet(ReferenceEqualityComparer.Instance);

    /// <summary>
    ///     Describes the rows deleted since <paramref name="before" /> by the foreign keys that restrict them.
    /// <paramref name="reader" /> opens the context that owns the rows when that is not the context of the SCIM
    ///     store.
    /// </summary>
    internal static List<ScimOwnedDeletionRestriction> Capture(
        DbContext db,
        HashSet<object> before,
        Func<DbConnection, DbContext>? reader = null
    )
    {
        var tracked = db
            .ChangeTracker
            .Entries()
            .ToArray();

        List<ScimOwnedDeletionRestriction> restrictions = [];
        foreach (var entry in tracked.Where(entry
            => entry.State == EntityState.Deleted && !before.Contains(entry.Entity)))
        {
            foreach (var foreignKey in entry
                .Metadata
                .GetReferencingForeignKeys()
                .Where(Restricts))
            {
                var values = foreignKey
                    .PrincipalKey
                    .Properties
                    .Select(property => entry.Property(property)
                        .OriginalValue)
                    .ToArray();

                // WHY: A dependent row that this unit already deletes or points elsewhere cannot be the row that
                // restricts the deletion. Only a committed row beyond those proves the restriction.
                var resolved = tracked.Count(dependent
                    => foreignKey.DeclaringEntityType.IsAssignableFrom(dependent.Metadata)
                    && Refers(dependent, foreignKey, values, original: true)
                    && (dependent.State == EntityState.Deleted
                        || !Refers(dependent, foreignKey, values, original: false)));

                restrictions.Add(new ScimOwnedDeletionRestriction(foreignKey, values, resolved, reader));
            }
        }

        return restrictions;
    }

    /// <summary>
    ///     Rejects the operation when a committed row still references a staged deletion through a restricting
    ///     foreign key. The caller has rolled the unit back, so the check reads the committed state.
    /// </summary>
    internal static async Task ThrowIfAnyHoldsAsync(
        DbContext store,
        IReadOnlyList<ScimOwnedDeletionRestriction> restrictions,
        CancellationToken cancellationToken
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var position = 0; position < restrictions.Count; position++)
        {
            var restriction = restrictions[position];
            if (await restriction
                .HoldsAsync(store, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Rejected();
            }
        }
    }

    private static bool Restricts(
        IForeignKey foreignKey
    ) => foreignKey
        .GetMappedConstraints()
        .Any(constraint => constraint.OnDeleteAction is ReferentialAction.Restrict or ReferentialAction.NoAction);

    private static bool Refers(
        EntityEntry dependent,
        IForeignKey foreignKey,
        object?[] values,
        bool original
    ) => foreignKey
        .Properties
        .Select((property, index) =>
        {
            var column = dependent.Property(property);

            return Equals(
                original
                    ? column.OriginalValue
                    : column.CurrentValue,
                values[index]);
        })
        .All(matches => matches);

    private async Task<bool> HoldsAsync(
        DbContext store,
        CancellationToken cancellationToken
    )
    {
        var owner = _reader?.Invoke(store.Database.GetDbConnection());
        try
        {
            var count = s_count
                    .MakeGenericMethod(_foreignKey.DeclaringEntityType.ClrType)
                    .Invoke(null, [owner ?? store, this, cancellationToken]) as Task<int>
                ?? throw new InvalidOperationException("The count query returns a task.");

            return await count.ConfigureAwait(false) > _resolved;
        }
        finally
        {
            if (owner is not null)
            {
                await owner
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
        }
    }

    private static Task<int> CountAsync<TDependent>(
        DbContext db,
        ScimOwnedDeletionRestriction restriction,
        CancellationToken cancellationToken
    )
        where TDependent : class
    {
        var type = restriction._foreignKey.DeclaringEntityType;
        var rows = type.HasSharedClrType
            ? db.Set<TDependent>(type.Name)
            : db.Set<TDependent>();

        var row = Expression.Parameter(typeof(TDependent), "row");
        var matches = restriction
            ._foreignKey
            .Properties
            .Select((property, index) => (Expression)Expression.Equal(
                Expression.Call(s_column.MakeGenericMethod(property.ClrType), row, Expression.Constant(property.Name)),

                // WHY: A member of a captured object becomes a query parameter; a constant would be written into the
                // SQL text and would add one cached query per account.
                Expression.Convert(
                    Expression.Field(
                        Expression.Constant(new StrongBox<object?>(restriction._values[index])),
                        nameof(StrongBox<>.Value)),
                    property.ClrType)))
            .Aggregate(Expression.AndAlso);

        // WHY: The database constraint sees every row, so a host query filter must not hide one from this check.
        return rows
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(Expression.Lambda<Func<TDependent, bool>>(matches, row))
            .Take(restriction._resolved + 1)
            .CountAsync(cancellationToken);
    }
}
