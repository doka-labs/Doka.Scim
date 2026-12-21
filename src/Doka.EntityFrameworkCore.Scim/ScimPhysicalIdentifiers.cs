namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimPhysicalIdentifiers
{
    private static readonly UTF8Encoding s_utf8 = new(false, true);

    internal static void Apply(
        IConventionModel model,
        string? provider
    )
    {
        var plan = new Plan(provider, model.GetMaxIdentifierLength());
        foreach (var entity in model.GetEntityTypes())
        {
            plan.Collect(entity);
        }

        plan.Resolve();
    }

    private static string FoldSqliteName(
        string name
    ) => string.Create(
        name.Length,
        name,
        static (target, value) =>
        {
            for (var index = 0; index < value.Length; index++)
            {
                var c = value[index];
                target[index] = c is >= 'A' and <= 'Z'
                    ? char.ToLowerInvariant(c)
                    : c;
            }
        });

    /// <summary>
    /// Collects the physical names of every table, key, index and foreign key, then shortens or rejects the SCIM
    /// names that exceed the engine limit or collide in their engine namespace.
    /// </summary>
    private sealed class Plan
    {
        private readonly int _maximum;
        private readonly bool _mysql;
        private readonly List<Name> _names = [];
        private readonly bool _postgres;
        private readonly bool _sqlServer;
        private readonly bool _sqlite;

        public Plan(
            string? provider,
            int maximum
        )
        {
            _postgres = provider == "Npgsql.EntityFrameworkCore.PostgreSQL";
            _sqlite = provider == "Microsoft.EntityFrameworkCore.Sqlite";
            _mysql = provider == "Doka.EntityFrameworkCore.MySql";
            _sqlServer = provider == "Microsoft.EntityFrameworkCore.SqlServer";
            _maximum = maximum;
        }

        public void Collect(
            IConventionEntityType entity
        )
        {
            if (entity.GetTableName() is not { } table)
            {
                return;
            }

            var schema = entity.GetSchema() ?? string.Empty;
            var owned = entity.ClrType.Assembly == typeof(ScimModelBinding).Assembly;
            if (owned)
            {
                RequireOwnedIdentifiers(entity, schema, table);
            }

            _names.Add(
                new Name(
                    "TABLE",
                    schema,
                    "relation",
                    entity.Name,
                    table,
                    owned,
                    true,
                    null));

            var relation = new Relation(table, schema, owned);
            CollectKeys(entity, relation);
            CollectIndexes(entity, relation);
            CollectForeignKeys(entity, relation);
        }

        public void Resolve()
        {
            var groups = _names
                .GroupBy(n => IdentityKey(n.Schema, n.Space, n.Physical))
                .ToArray();

            var occupied = groups
                .Select(g => g.Key)
                .ToHashSet();

            foreach (var group in groups)
            {
                if (group.All(n => !n.Owned))
                {
                    continue;
                }

                if (_sqlite
                    && group.Key.Space == "relation"
                    && group.Key.Identifier.StartsWith("sqlite_", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The SCIM database identifier uses SQLite's reserved sqlite_ prefix for tables and indexes.");
                }

                var collision = group
                    .Select(n => (n.Kind, n.Identity))
                    .Distinct()
                    .Skip(1)
                    .Any();

                foreach (var name in group.Where(n => n.Owned))
                {
                    ResolveOwned(group, name, collision, occupied);
                }
            }
        }

        private void RequireOwnedIdentifiers(
            IConventionEntityType entity,
            string schema,
            string table
        )
        {
            if (schema.Length > 0)
            {
                RequireIdentifier(schema);
            }

            RequireIdentifier(table);
            var storeObject = StoreObjectIdentifier.Table(table, entity.GetSchema());
            foreach (var column in ((ITypeBase)entity)
                .GetFlattenedProperties()
                .Select(p => p.GetColumnName(storeObject))
                .OfType<string>())
            {
                RequireIdentifier(column);
            }
        }

        private void CollectKeys(
            IConventionEntityType entity,
            Relation relation
        )
        {
            foreach (var key in entity.GetDeclaredKeys())
            {
                if (key.GetName() is not { } name)
                {
                    continue;
                }

                var space = _postgres || _sqlServer
                    ? "relation"
                    : "key:" + relation.Table;

                Add(
                    relation,
                    "KEY",
                    space,
                    key.Properties,
                    name,
                    key.GetNameConfigurationSource(),
                    replacement => ((IMutableKey)key).SetName(replacement));
            }
        }

        private void CollectIndexes(
            IConventionEntityType entity,
            Relation relation
        )
        {
            foreach (var index in entity.GetDeclaredIndexes())
            {
                if (index.GetDatabaseName() is not { } name)
                {
                    continue;
                }

                var space = _mysql || _sqlServer
                    ? "index:" + relation.Table
                    : "relation";

                Add(
                    relation,
                    "IX",
                    space,
                    index.Properties,
                    name,
                    index.GetDatabaseNameConfigurationSource(),
                    replacement => ((IMutableIndex)index).SetDatabaseName(replacement));
            }
        }

        private void CollectForeignKeys(
            IConventionEntityType entity,
            Relation relation
        )
        {
            foreach (var fk in entity.GetDeclaredForeignKeys())
            {
                if (fk.GetConstraintName() is not { } name)
                {
                    continue;
                }

                var principal = fk.PrincipalEntityType.GetSchemaQualifiedTableName() ?? fk.PrincipalEntityType.Name;
                Add(
                    relation,
                    "FK",
                    ForeignKeySpace(relation.Table),
                    fk.Properties,
                    name,
                    fk.GetConstraintNameConfigurationSource(),
                    replacement => ((IMutableForeignKey)fk).SetConstraintName(replacement),
                    principal);
            }
        }

        private string ForeignKeySpace(
            string table
        )
        {
            if (_sqlServer)
            {
                return "relation";
            }

            return _mysql
                ? "foreign-key"
                : "foreign-key:" + table;
        }

        private void Add(
            Relation relation,
            string kind,
            string space,
            IReadOnlyList<IReadOnlyProperty> columns,
            string value,
            ConfigurationSource? source,
            Action<string> rename,
            string? principal = null
        )
        {
            var identity = JsonSerializer.Serialize(
                new
                {
                    table = relation.Table,
                    columns = columns.Select(p => p.Name),
                    principal,
                });

            _names.Add(
                new Name(
                    kind,
                    relation.Schema,
                    space,
                    identity,
                    value,
                    relation.Owned,
                    source > ConfigurationSource.Convention,
                    rename));
        }

        /// <summary>
        /// Keeps a valid unique SCIM name, rejects an explicit one that cannot stay, and otherwise renames it to a
        /// stable digest-based name.
        /// </summary>
        private void ResolveOwned(
            IGrouping<(string Schema, string Space, string Identifier), Name> group,
            Name name,
            bool collision,
            HashSet<(string Schema, string Space, string Identifier)> occupied
        )
        {
            if (_mysql
                && name.Kind == "IX"
                && (name.Physical.EndsWith(' ')
                    || string.Equals(name.Physical, "PRIMARY", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    "The SCIM database identifier for a secondary index cannot be PRIMARY or end "
                    + "in a space on MariaDB or MySQL.");
            }

            var tooLong = Length(name.Physical) > _maximum;
            if (!tooLong
                && !collision)
            {
                return;
            }

            if (name.Explicit
                || name.Rename is null)
            {
                if (tooLong || group.Any(other => other != name && (other.Explicit || !other.Owned)))
                {
                    throw new InvalidOperationException(
                        "The configured SCIM database identifier exceeds the engine limit or "
                        + "conflicts with another object.");
                }

                return;
            }

            var digest = ScimIdentityReservation.KeyFor(name.Schema, name.Kind, name.Identity);
            var shortened = "SCIM_" + name.Kind + "_" + digest[..32];
            if (shortened.Length > _maximum
                || !occupied.Add(IdentityKey(name.Schema, name.Space, shortened)))
            {
                throw new InvalidOperationException(
                    "A generated SCIM database identifier conflicts with another object.");
            }

            name.Rename(shortened);
        }

        private (string Schema, string Space, string Identifier) IdentityKey(
            string schema,
            string space,
            string identifier
        ) => _sqlite
            ? (string.Empty, FoldSqliteName(space), FoldSqliteName(identifier))
            : (schema, space, identifier);

        private void RequireIdentifier(
            string value
        )
        {
            if (Length(value) > _maximum
                || (_mysql && value.EndsWith(' ')))
            {
                throw new InvalidOperationException(
                    "The configured SCIM database identifier exceeds the engine limit or has an invalid ending.");
            }
        }

        private int Length(
            string value
        )
        {
            if (value.Length == 0
                || value.Contains('\0', StringComparison.Ordinal)
                || (_mysql && value.Any(char.IsSurrogate)))
            {
                throw new InvalidOperationException("The SCIM database identifier contains an unsupported character.");
            }

            try
            {
                var bytes = s_utf8.GetByteCount(value);

                return _postgres
                    ? bytes
                    : value.Length;
            }
            catch (EncoderFallbackException error)
            {
                throw new InvalidOperationException("The SCIM database identifier is not valid Unicode.", error);
            }
        }
    }

    /// <summary>The table an entity maps to and whether the SCIM model owns it.</summary>
    private readonly record struct Relation(
        string Table,
        string Schema,
        bool Owned
    );

    private sealed record Name(
        string Kind,
        string Schema,
        string Space,
        string Identity,
        string Physical,
        bool Owned,
        bool Explicit,
        Action<string>? Rename
    );
}
