namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private (string Resource, string Link)[]? AccountWriteLocks(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string userId
    )
    {
        if (!IsUser(type))
        {
            return null;
        }

        var keys = _resourceMappings
            .OfType<ScimAccountMapping<TContext>>()
            .Where(mapping => mapping.Policy.Covers(scope.TenantId))
            .Select(mapping => mapping.LockKeys(scope, userId))
            .OrderBy(key => key.Link, StringComparer.Ordinal)
            .ToArray();

        return keys.Length == 0
            ? null
            : keys;
    }

    private async Task LockAccountSourceAsync(
        IReadOnlyList<(string Resource, string Link)> keys,
        CancellationToken cancellationToken
    )
    {
        // WHY: SQLite already owns the writer slot through the provider's immediate serializable transaction.
        if (_context.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            return;
        }

        await LockSourceRowAsync(typeof(ScimResourceRecord), keys[0].Resource, cancellationToken)
            .ConfigureAwait(false);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < keys.Count; index++)
        {
            var key = keys[index];
            await LockSourceRowAsync(typeof(ScimAccountLink), key.Link, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task LockSourceRowAsync(
        Type rowType,
        string storageKey,
        CancellationToken cancellationToken
    )
    {
        var model = _context.Model.RequiredEntityType(rowType);
        var table = StoreObjectIdentifier.Table(model.RequiredTableName(), model.GetSchema());
        var sql = _context.GetService<ISqlGenerationHelper>();
        var resource = sql.DelimitIdentifier(table.Name, table.Schema);
        var key = sql.DelimitIdentifier(
            model
                .RequiredPrimaryKey()
                .Properties
                .Single()
                .RequiredColumnName(table));

        var value = sql.DelimitIdentifier("Value");
        if (_context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            // WHY: PostgreSQL takes the snapshot of a serializable transaction before the first statement waits for
            // its row lock. A waiter that only locks the row then runs on a snapshot from before the commit of the
            // preceding holder, for example without the link that holder added. Writing the row lets the engine end
            // such a waiter with a serialization failure, and the caller starts again before any host code has run.
            var write = $"UPDATE {resource} SET {key} = {key} WHERE {key} = {{0}}";
            await _context
                .Database
                .ExecuteSqlRawAsync(write, [storageKey], cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Lock the resource before reading the link or invoking host code, in the same order used by ordinary SCIM
        // writes.
        var query = _context.Database.ProviderName switch
        {
            "Doka.EntityFrameworkCore.MySql" or "Npgsql.EntityFrameworkCore.PostgreSQL" =>
                $"SELECT {key} AS {value} FROM {resource} WHERE {key} = {{0}} FOR UPDATE",
            "Microsoft.EntityFrameworkCore.SqlServer" =>
                $"SELECT {key} AS {value} FROM {resource} WITH (UPDLOCK, HOLDLOCK) WHERE {key} = {{0}}",
            _ => throw new InvalidOperationException("The selected database cannot lock the source row."),
        };

        await _context
            .Database
            .SqlQueryRaw<string>(query, storageKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
