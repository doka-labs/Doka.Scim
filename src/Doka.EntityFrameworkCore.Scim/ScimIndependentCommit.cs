namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Writes rows that commit on their own, next to the unit of work of the host.</summary>
internal static class ScimIndependentCommit
{
    /// <summary>The expired rows one write removes at most.</summary>
    /// <remarks>
    ///     WHY: Each write adds one row and removes up to this many, so expired rows cannot pile up, and no request
    ///     pays for deleting all of them at once.
    /// </remarks>
    internal const int ExpiredRowsPerWrite = 100;

    /// <summary>Reports whether a statement of the context commits on its own.</summary>
    internal static bool IsPossible(
        DbContext db
    )
    {
        db
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        return db.Database.CurrentTransaction is null && Transaction.Current is null;
    }

    /// <summary>Inserts one row with one statement.</summary>
    /// <param name="db">The context without a transaction.</param>
    /// <param name="values">The properties of the row with their values.</param>
    /// <param name="cancellationToken">The token that ends the statement.</param>
    /// <exception cref="DbException">The database refused the row, for example because its key exists.</exception>
    internal static async Task InsertAsync<TEntity>(
        DbContext db,
        (string Property, object Value)[] values,
        CancellationToken cancellationToken
    )
    {
        var table = ScimSqlTable.Of<TEntity>(db);
        var sql = db.GetService<ISqlGenerationHelper>();

        // WHY: SaveChanges would also write the unrelated pending entries of the host change tracker.
        await db
            .Database
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            await using var command = db
                .Database
                .GetDbConnection()
                .CreateCommand();

            foreach (var (property, value) in values)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = sql.GenerateParameterName(property);
                parameter.Value = value;
                command.Parameters.Add(parameter);
            }

            var columns = string.Join(", ", values.Select(item => table.Column(item.Property)));
            var placeholders = string.Join(
                ", ",
                values.Select(item => sql.GenerateParameterNamePlaceholder(item.Property)));

            command.CommandText = $"INSERT INTO {table.Name} ({columns}) VALUES ({placeholders})";
            await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await db
                .Database
                .CloseConnectionAsync()
                .ConfigureAwait(false);
        }
    }
}
