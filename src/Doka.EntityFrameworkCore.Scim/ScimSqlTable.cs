namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Names a mapped table and its columns, quoted for a raw statement of the engine.</summary>
internal sealed class ScimSqlTable
{
    private readonly IEntityType _entity;
    private readonly ISqlGenerationHelper _sql;
    private readonly StoreObjectIdentifier _table;

    private ScimSqlTable(
        IEntityType entity,
        ISqlGenerationHelper sql
    )
    {
        _entity = entity;
        _sql = sql;
        _table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
    }

    /// <summary>Gets the quoted name with its schema.</summary>
    internal string Name => _sql.DelimitIdentifier(_table.Name, _table.Schema);

    /// <summary>Gets the quoted name without its schema.</summary>
    internal string Alias => _sql.DelimitIdentifier(_table.Name);

    internal static ScimSqlTable Of<TEntity>(
        DbContext db
    ) => new(db.Model.RequiredEntityType(typeof(TEntity)), db.GetService<ISqlGenerationHelper>());

    /// <summary>Returns the quoted column of a property.</summary>
    internal string Column(
        string property
    ) => _sql.DelimitIdentifier(
        _entity
            .GetProperty(property)
            .RequiredColumnName(_table));
}
